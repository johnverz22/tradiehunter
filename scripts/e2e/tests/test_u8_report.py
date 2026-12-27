"""Tests for the U8 hardening helpers: native gaps, runtime budget, summary, --repeat (plan 12 U8.1, U8.3, U8.4)."""
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from e2e import flows as flow_registry
from e2e import run as flow_runner
from e2e.lib.flow import Flow
from e2e.lib.report import (
    RUNTIME_BUDGET_S, linz_key_present, native_gap_lines, over_budget, write_report, write_summary,
)
from e2e.lib.stage import Show


class NativeGapTests(unittest.TestCase):
    def test_static_gaps_and_linz_fallback(self):
        f = Flow(id="g", title="G", actors=("homeowner",), native_gaps=("picker",), uses_linz=True)
        self.assertEqual(native_gap_lines(f, True), ["picker"])
        lines = native_gap_lines(f, False)
        self.assertEqual(lines[0], "picker")
        self.assertIn("LINZ_API_KEY is not set", lines[1])

    def test_linz_not_reported_for_flows_that_do_not_use_it(self):
        f = Flow(id="g", title="G", actors=("homeowner",))
        self.assertEqual(native_gap_lines(f, False), [])

    def test_linz_key_from_env_or_dotenv(self):
        with tempfile.TemporaryDirectory() as d, mock.patch.dict(os.environ, {}, clear=False):
            os.environ.pop("LINZ_API_KEY", None)
            env = Path(d) / ".env"
            self.assertFalse(linz_key_present(env))
            env.write_text("LINZ_API_KEY=\nOTHER=1\n")
            self.assertFalse(linz_key_present(env))
            env.write_text("LINZ_API_KEY='abc123'\n")
            self.assertTrue(linz_key_present(env))
            env.write_text("")
            os.environ["LINZ_API_KEY"] = "x"
            self.assertTrue(linz_key_present(env))

    def test_registered_picker_flows_declare_gaps(self):
        reg = flow_registry.discover_flows()
        for fid in ("booking_hourly", "payment_receipt_resubmit", "booking_dispute", "tradie_verification"):
            self.assertTrue(reg[fid].native_gaps, fid)
        self.assertTrue(reg["booking_hourly"].uses_linz)


class BudgetTests(unittest.TestCase):
    def test_over_budget_exempts_opt_in(self):
        normal = Flow(id="n", title="N", actors=("homeowner",))
        slow = Flow(id="s", title="S", actors=("homeowner",), opt_in="waits 17 minutes")
        self.assertFalse(over_budget(normal, RUNTIME_BUDGET_S))
        self.assertTrue(over_budget(normal, RUNTIME_BUDGET_S + 1))
        self.assertFalse(over_budget(slow, 1020))
        self.assertTrue(over_budget(normal, 100, budget=60))


class ReportTests(unittest.TestCase):
    def test_write_report_includes_gaps_and_runtime(self):
        with tempfile.TemporaryDirectory() as d:
            write_report(Show(False), Path(d), True, native_gaps=["picker"], runtime_s=125.4)
            data = json.loads((Path(d) / "timeline.json").read_text())
            self.assertEqual(data["nativeGaps"], ["picker"])
            self.assertEqual(data["runtimeSeconds"], 125.4)
            md = (Path(d) / "timeline.md").read_text()
            self.assertIn("## Native gaps", md)
            self.assertIn("Runtime: 2m05s", md)

    def test_write_summary_marks_over_budget_and_lists_gaps_once(self):
        results = [
            {"flow": "a", "run": 1, "ok": True, "seconds": 500, "overBudget": True, "optIn": False, "nativeGaps": ["picker"]},
            {"flow": "a", "run": 2, "ok": True, "seconds": 90, "overBudget": False, "optIn": False, "nativeGaps": ["picker"]},
            {"flow": "b", "run": 1, "ok": False, "seconds": 1020, "overBudget": False, "optIn": True, "nativeGaps": []},
        ]
        with tempfile.TemporaryDirectory() as d:
            write_summary(Path(d), results)
            md = (Path(d) / "summary.md").read_text()
            self.assertIn("OVER BUDGET", md)
            self.assertIn("opt-in, exempt", md)
            self.assertEqual(md.count("**a**: picker"), 1)
            self.assertEqual(json.loads((Path(d) / "summary.json").read_text())["budgetSeconds"], RUNTIME_BUDGET_S)


class RepeatTests(unittest.TestCase):
    def test_repeat_runs_each_flow_n_times_on_one_fabric(self):
        flow = Flow(id="rep_probe", title="R", actors=("homeowner",))
        calls = []

        def fake_run(flow, args, manifest_path, manifest, sims, run_dir, provisioned, interactive_countdown):
            calls.append((flow.id, args._run_no, interactive_countdown))
            return True, None

        with tempfile.TemporaryDirectory() as d:
            mp = Path(d) / "m.json"
            mp.write_text("{}")
            with mock.patch.object(flow_runner, "resolve_flows", return_value=[flow]), \
                 mock.patch.object(flow_runner, "preflight", return_value=({}, flow.personas)), \
                 mock.patch.object(flow_runner, "load_manifest", return_value={"runId": "x"}), \
                 mock.patch.object(flow_runner, "run_single_flow", side_effect=fake_run), \
                 mock.patch.object(flow_runner, "provision_fabric") as prov, \
                 mock.patch.object(flow_runner, "cleanup_fabric") as clean, \
                 mock.patch.object(flow_runner, "pin_staff_verification", return_value=None), \
                 mock.patch.object(flow_runner.tempfile, "gettempdir", return_value=d):
                prov.return_value = mp
                rc = flow_runner.main(["rep_probe", "--repeat", "2"])
        self.assertEqual(rc, 0)
        self.assertEqual(calls, [("rep_probe", 1, True), ("rep_probe", 2, False)])
        prov.assert_called_once()
        clean.assert_called_once()  # once at the very end, never between runs

    def test_repeat_rejects_zero(self):
        flow = Flow(id="rep_probe", title="R", actors=("homeowner",))
        with mock.patch.object(flow_runner, "resolve_flows", return_value=[flow]), \
             mock.patch.object(flow_runner, "preflight", return_value=({}, flow.personas)), \
             self.assertRaises(SystemExit):
            flow_runner.main(["rep_probe", "--repeat", "0"])


class FallbackAndGapTests(unittest.TestCase):
    def _run_with_show(self, flow: Flow, show_setup, allow_fallbacks: bool = False):
        import types

        args = types.SimpleNamespace(
            say=False, capture_sims=False, port=0, timeout=10,
            pace=0, theme="light", no_arrange=True, countdown=0,
            wait_enter=False, record=False, allow_fallbacks=allow_fallbacks,
        )
        show = Show(False)
        show_setup(show)
        show.signals["admin_done"] = 1.0
        fake_server = mock.Mock()
        with tempfile.TemporaryDirectory() as d, \
             mock.patch.multiple(
                 flow_runner,
                 Show=lambda say: show,
                 start_signal_server=lambda s, port: fake_server,
                 http=lambda *a, **k: (200, {}),
                 read_payment_header=lambda: None,
             ):
            # Prevent spawning real browser actor by overriding has_admin via a non-admin flow or mocking Actor.
            ok, err = flow_runner.run_single_flow(
                flow, args, Path(d) / "m.json", {}, {}, Path(d), False, False,
            )
            return ok, err, Path(d)

    def test_fallback_fails_by_default_and_passes_with_allow_fallbacks(self):
        flow = Flow(id="fb_probe", title="FB", actors=("admin",), done_signals=("admin_done",))
        with mock.patch.object(flow_runner, "Actor", side_effect=AssertionError("should not spawn")), \
             mock.patch.object(Flow, "has_admin", new_callable=mock.PropertyMock, return_value=False):
            ok, err, _ = self._run_with_show(flow, lambda s: s.add_fallback("homeowner", "button missing"), allow_fallbacks=False)
            self.assertFalse(ok)
            self.assertIn("API fallback", err)

            ok2, err2, _ = self._run_with_show(flow, lambda s: s.add_fallback("homeowner", "button missing"), allow_fallbacks=True)
            self.assertTrue(ok2, err2)

    def test_gap_requires_native_gaps_on_flow(self):
        no_gaps = Flow(id="gap_bad", title="G", actors=("admin",), done_signals=("admin_done",))
        with_gaps = Flow(id="gap_ok", title="G", actors=("admin",), done_signals=("admin_done",), native_gaps=("picker",))
        with mock.patch.object(Flow, "has_admin", new_callable=mock.PropertyMock, return_value=False):
            ok, err, _ = self._run_with_show(no_gaps, lambda s: s.add_gap("homeowner", "picker"))
            self.assertFalse(ok)
            self.assertIn("native_gaps is empty", err)

            ok2, err2, _ = self._run_with_show(with_gaps, lambda s: s.add_gap("homeowner", "picker"))
            self.assertTrue(ok2, err2)


if __name__ == "__main__":
    unittest.main()
