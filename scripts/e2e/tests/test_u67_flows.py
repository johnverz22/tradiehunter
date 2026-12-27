"""Stack-free tests for the U6.7 follow-ups (plan 12 T8.3 onward). One class per task as each lands."""
import unittest
from unittest import mock

from e2e import flows as flow_registry
from e2e.lib.api import StepFailed
from e2e.lib.asserts import other_than, parse_utc, quote_validity_hours


def _flow(flow_id):
    flow_registry.discover_flows()
    return flow_registry.REGISTRY[flow_id]


class _Ctx:
    def __init__(self, data=None):
        self.data = data or {}
        self.manifest = {}

    def token(self, role, index=0):
        return f"{role}-token"


class TimestampHelperTests(unittest.TestCase):
    def test_parse_utc_reads_dotnet_timestamps(self):
        for text in ("2026-12-03T10:00:00Z", "2026-12-03T10:00:00.1234567Z", "2026-12-03T10:00:00.12", "2026-12-03T18:00:00+08:00"):
            parsed = parse_utc(text)
            self.assertIsNotNone(parsed, text)
            self.assertEqual(parsed.utcoffset().total_seconds(), 0, text)
        self.assertEqual(parse_utc("2026-12-03T18:00:00+08:00"), parse_utc("2026-12-03T10:00:00Z"))

    def test_parse_utc_returns_none_for_junk(self):
        for value in (None, "", "soon", 5):
            self.assertIsNone(parse_utc(value))

    def test_quote_validity_hours_is_valid_until_minus_created(self):
        quote = {"createdAtUtc": "2026-12-03T10:00:00.1000000Z", "validUntilUtc": "2026-12-07T10:00:00.2000000Z"}
        self.assertAlmostEqual(quote_validity_hours(quote), 96.0, delta=0.001)

    def test_quote_validity_hours_fails_by_name_when_a_timestamp_is_missing(self):
        with self.assertRaises(StepFailed) as err:
            quote_validity_hours({"createdAtUtc": "2026-12-03T10:00:00Z"})
        self.assertIn("timestamps", str(err.exception))

    def test_other_than_always_differs_and_stays_in_range(self):
        for current in (1, 25, 96, 97, 719, 720):
            for preferred in (25, 97):
                value = other_than(current, preferred)
                self.assertNotEqual(value, current)
                self.assertTrue(1 <= value <= 720, (current, preferred, value))


class _Windows:
    """Fake quote-settings endpoint shared by get / http."""

    def __init__(self, board=72, validity=96):
        self.state = {"boardWindowHours": board, "validityHours": validity}
        self.puts = []

    def get(self, path, token=None):
        return dict(self.state) if path == "/admin/settings/quotes" else {}

    def http(self, method, url, body=None, token=None, **kw):
        if method == "PUT" and url.endswith("/admin/settings/quotes"):
            self.puts.append(dict(body))
            self.state.update(body)
            return 200, dict(self.state)
        return 500, {}


class BookingProjectValidityTests(unittest.TestCase):
    def _patch(self, windows, **extra):
        from e2e.flows import booking_project as mod

        patches = {"pin_platform": lambda ctx: None, "superadmin_token": lambda: "sa", "get": windows.get, "http": windows.http, **extra}
        return mock.patch.multiple(mod, **patches)

    def test_quote_validity_check_accepts_the_set_value_and_rejects_another(self):
        from e2e.flows.booking_project import _quote_validity_is

        quote = {"id": 1, "createdAtUtc": "2026-12-03T10:00:00Z", "validUntilUtc": "2026-12-07T11:00:00Z"}  # 97 h
        _quote_validity_is(quote, 97, "ok")
        with self.assertRaises(StepFailed) as err:
            _quote_validity_is(quote, 96, "wrong")
        self.assertIn("expected ~96 h", str(err.exception))

    def test_a_few_seconds_of_server_skew_is_tolerated_but_minutes_are_not(self):
        from e2e.flows.booking_project import _quote_validity_is

        _quote_validity_is({"createdAtUtc": "2026-12-03T10:00:00Z", "validUntilUtc": "2026-12-07T11:00:20Z"}, 97, "skew")
        with self.assertRaises(StepFailed):
            _quote_validity_is({"createdAtUtc": "2026-12-03T10:00:00Z", "validUntilUtc": "2026-12-07T11:10:00Z"}, 97, "late")

    def test_existing_quotes_must_not_move(self):
        from e2e.flows.booking_project import _assert_validity_unchanged

        _assert_validity_unchanged({1: "a", 2: "b"}, {1: "a", 2: "b"})
        with self.assertRaises(StepFailed):
            _assert_validity_unchanged({1: "a", 2: "b"}, {1: "a", 2: "c"})
        with self.assertRaises(StepFailed):
            _assert_validity_unchanged({1: "a", 2: "b"}, {1: "a"})

    def test_pre_roll_sets_a_different_validity_and_reports_the_originals(self):
        from e2e.flows import booking_project as mod

        for orig in (96, 97, 720):
            windows = _Windows(72, orig)
            with self._patch(windows, _prepare_jobs=lambda ctx: {"job": "7"}):
                data = mod._pre_roll(_Ctx())
            self.assertEqual((data["orig_board"], data["orig_validity"], data["job"]), ("72", str(orig), "7"))
            self.assertNotEqual(int(data["validity_during"]), orig)
            self.assertEqual(windows.state["validityHours"], int(data["validity_during"]))
            self.assertEqual(windows.state["boardWindowHours"], 72, "the board window is never touched")

    def test_a_missing_superadmin_fails_before_anything_changes(self):
        from e2e.flows import booking_project as mod

        windows = _Windows()

        def no_superadmin():
            raise RuntimeError("cannot log in as superadmin - set FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD")

        with self._patch(windows, superadmin_token=no_superadmin):
            with self.assertRaises(RuntimeError) as err:
                mod._pre_roll(_Ctx())
        self.assertIn("FIXO_ADMIN_EMAIL", str(err.exception))
        self.assertEqual(windows.puts, [])

    def test_a_pre_roll_failure_after_the_change_restores_the_windows(self):
        from e2e.flows import booking_project as mod

        windows = _Windows(72, 96)

        def boom(ctx):
            raise RuntimeError("need 3 distinct tradie ids")

        with self._patch(windows, _prepare_jobs=boom):
            with self.assertRaises(RuntimeError):
                mod._pre_roll(_Ctx())
        self.assertEqual(windows.state, {"boardWindowHours": 72, "validityHours": 96})
        self.assertEqual(len(windows.puts), 2, "one change, one restore")

    def test_post_asserts_restore_the_windows_even_when_a_check_fails(self):
        from e2e.flows import booking_project as mod

        windows = _Windows(72, 97)
        data = {"orig_board": "72", "orig_validity": "96", "validity_during": "97"}

        def failing(ctx):
            raise StepFailed("loser quote not Declined")

        with self._patch(windows, _post_asserts_body=failing):
            with self.assertRaises(StepFailed) as err:
                mod._post_asserts(_Ctx(data))
        self.assertIn("loser quote", str(err.exception), "the restore must not mask the real failure")
        self.assertEqual(windows.state["validityHours"], 96)

    def test_cleanup_restores_a_changed_setting_and_leaves_an_unchanged_one_alone(self):
        from e2e.flows import booking_project as mod

        data = {"orig_board": "72", "orig_validity": "96"}
        changed = _Windows(72, 97)
        with self._patch(changed):
            mod._cleanup(_Ctx(data))
        self.assertEqual(changed.state["validityHours"], 96)

        clean = _Windows(72, 96)
        with self._patch(clean):
            mod._cleanup(_Ctx(data))
        self.assertEqual(clean.puts, [], "no needless write (and audit row) when nothing changed")

    def test_cleanup_does_nothing_when_the_pre_roll_never_recorded_the_originals(self):
        from e2e.flows import booking_project as mod

        windows = _Windows()
        with self._patch(windows):
            mod._cleanup(_Ctx({}))
        self.assertEqual(windows.puts, [])

    def test_a_failed_restore_is_reported_not_swallowed_by_cleanup(self):
        from e2e.flows import booking_project as mod

        windows = _Windows(72, 97)
        windows.http = lambda *a, **k: (500, {})
        with self._patch(windows):
            with self.assertRaises(StepFailed):
                mod._cleanup(_Ctx({"orig_board": "72", "orig_validity": "96"}))

    def test_the_flow_registers_the_cleanup_hook(self):
        flow = _flow("booking_project")
        self.assertIsNotNone(flow.cleanup)
        self.assertEqual(flow.personas.staff, 1)


if __name__ == "__main__":
    unittest.main()


class OptInRegistryTests(unittest.TestCase):
    def setUp(self):
        self._orig_registry = dict(flow_registry.REGISTRY)
        self._orig_discovered = flow_registry._DISCOVERED
        flow_registry.REGISTRY.clear()
        flow_registry._DISCOVERED = True
        from e2e.lib.flow import Flow

        self.Flow = Flow
        flow_registry.register(Flow(id="booking_cancel", title="Cancel", actors=("homeowner",)))
        flow_registry.register(Flow(id="booking_no_show", title="No show", actors=("homeowner",), opt_in="slow"))
        flow_registry.register(Flow(id="booking_dispute", title="Dispute", actors=("homeowner",)))
        flow_registry.register(Flow(id="admin_ops", title="Ops", actors=("admin",), parked="why"))

    def tearDown(self):
        flow_registry.REGISTRY.clear()
        flow_registry.REGISTRY.update(self._orig_registry)
        flow_registry._DISCOVERED = self._orig_discovered

    def _ids(self, **kw):
        return [f.id for f in flow_registry.resolve_flows(**kw)]

    def test_tour_and_all_leave_out_opt_in_and_parked_flows(self):
        self.assertEqual(self._ids(tour=True), ["booking_cancel", "booking_dispute"])
        self.assertEqual(self._ids(run_all=True), ["booking_cancel", "booking_dispute"])

    def test_only_brings_an_opt_in_flow_into_the_tour_in_its_tour_position(self):
        self.assertEqual(self._ids(tour=True, only=["booking_no_show"]), ["booking_no_show"])
        self.assertEqual(
            self._ids(tour=True, only=["booking_cancel", "booking_no_show", "booking_dispute"]),
            ["booking_cancel", "booking_no_show", "booking_dispute"],
        )
        self.assertEqual(self._ids(run_all=True, only=["booking_no_show"]), ["booking_no_show"])

    def test_only_does_not_unpark_a_parked_flow(self):
        self.assertEqual(self._ids(tour=True, only=["admin_ops"]), [])

    def test_a_named_opt_in_flow_runs(self):
        self.assertEqual(self._ids(flow_ids=["booking_no_show"]), ["booking_no_show"])


class _Api:
    """Fake API for booking_no_show: records calls, serves canned reads."""

    def __init__(self, start, **over):
        self.start = start
        self.posts = []
        self.statuses = {"homeowner-token": "Booked", "tradie-token": "Booked"}
        self.flags = [{"type": "RepeatNoShow", "resolved": False, "note": "Reported by homeowner for job 7"}]
        self.refunds = []
        self.history = [{"fromStatus": "Booked", "toStatus": "Cancelled"}]
        self.second_report_refused = True
        self.__dict__.update(over)

    def get(self, path, token=None):
        if path == "/profile":
            return {"id": "tr-id"}
        if path == "/jobs/7":
            return {"scheduledStartUtc": self.start.strftime("%Y-%m-%dT%H:%M:%S.0000000Z"), "flowVersion": 2}
        if path == "/admin/jobs/7":
            return {"statusHistory": self.history}
        if path == "/admin/users/tr-id":
            return {"flags": self.flags}
        if path.startswith("/admin/refunds/pending"):
            return {"items": self.refunds}
        return {}

    def post(self, path, token, body=None):
        self.posts.append((path, body))
        if path == "/jobs":
            return {"id": 7}
        if path == "/jobs/7/request":
            return {"id": "offer-1"}
        if path == "/jobs/7/no-show" and not self.second_report_refused:
            return {"status": "Cancelled"}
        if path == "/jobs/7/no-show":
            raise StepFailed("HTTP 409")
        return {}


class BookingNoShowTests(unittest.TestCase):
    def _patch(self, api, **extra):
        from e2e.flows import booking_no_show as mod

        patches = {
            "get": api.get,
            "post": api.post,
            "status_of": lambda job, token: api.statuses[token],
            "poll": lambda desc, fn, timeout=None: None,
            **extra,
        }
        return mock.patch.multiple(mod, **patches)

    def _start(self, seconds=100):
        from datetime import datetime, timedelta, timezone

        return datetime.now(timezone.utc) + timedelta(seconds=seconds)

    def test_descriptor_is_opt_in_not_parked_and_has_room_for_the_wait(self):
        flow = _flow("booking_no_show")
        self.assertIsNone(flow.parked)
        self.assertTrue(flow.opt_in)
        self.assertEqual(flow.actors, ("homeowner", "tradie"))
        self.assertGreaterEqual(flow.timeout_s, 25 * 60)

    def test_the_window_opens_fifteen_minutes_plus_a_margin_after_the_start(self):
        from datetime import datetime, timedelta, timezone
        from e2e.flows.booking_no_show import no_show_open_at

        start = datetime(2026, 12, 3, 10, 0, tzinfo=timezone.utc)
        opens = no_show_open_at(start)
        self.assertGreater(opens - start, timedelta(minutes=15))
        self.assertLess(opens - start, timedelta(minutes=17))

    def test_pre_roll_books_a_job_that_starts_shortly_in_the_future(self):
        from e2e.flows import booking_no_show as mod

        api = _Api(self._start(100))
        with self._patch(api):
            data = mod._pre_roll(_Ctx())
        create = dict(api.posts)["/jobs"]
        self.assertEqual(create["timingPreference"], "SpecificDate")
        self.assertTrue(create["scheduledStartUtc"].endswith("Z"), "the API requires a UTC offset")
        self.assertIn(("/jobs/7/offers/offer-1/respond", {"response": "Accepted"}), api.posts)
        self.assertEqual(data["job"], "7")
        self.assertEqual(data["tradie_id"], "tr-id")
        self.assertLess(data["scheduled_start_utc"], data["no_show_open_at_utc"])

    def test_pre_roll_fails_when_booking_finished_after_the_start(self):
        from e2e.flows import booking_no_show as mod

        api = _Api(self._start(-5))
        with self._patch(api):
            with self.assertRaises(StepFailed) as err:
                mod._pre_roll(_Ctx())
        self.assertIn("after the scheduled start", str(err.exception))

    def test_pre_roll_never_edits_the_start_into_the_past(self):
        from e2e.flows import booking_no_show as mod

        api = _Api(self._start(100))
        with self._patch(api):
            mod._pre_roll(_Ctx())
        self.assertFalse([p for p in api.posts if p[0].startswith("/jobs/7") and "scheduledStartUtc" in (p[1] or {})])

    def _asserts(self, api):
        from e2e.flows import booking_no_show as mod

        data = {"job": "7", "tradie_id": "tr-id"}
        api.statuses = {"homeowner-token": "Cancelled", "tradie-token": "Cancelled"}
        with self._patch(api, expect_http_error=_expect_error):
            mod._post_asserts(_Ctx(data))

    def test_post_asserts_pass_on_the_expected_outcome(self):
        self._asserts(_Api(self._start()))

    def test_post_asserts_fail_when_the_tradie_still_sees_a_booked_job(self):
        api = _Api(self._start())
        from e2e.flows import booking_no_show as mod

        api.statuses = {"homeowner-token": "Cancelled", "tradie-token": "Booked"}
        with self._patch(api, expect_http_error=_expect_error):
            with self.assertRaises(StepFailed) as err:
                mod._post_asserts(_Ctx({"job": "7", "tradie_id": "tr-id"}))
        self.assertIn("tradie sees the job", str(err.exception))

    def test_post_asserts_fail_without_the_flag_or_with_one_for_another_job(self):
        for flags in ([], [{"type": "RepeatNoShow", "resolved": False, "note": "Reported by homeowner for job 99"}]):
            with self.assertRaises(StepFailed):
                self._asserts(_Api(self._start(), flags=flags))

    def test_post_asserts_fail_if_a_second_report_is_accepted(self):
        with self.assertRaises(StepFailed):
            self._asserts(_Api(self._start(), second_report_refused=False))

    def test_post_asserts_fail_if_a_refund_was_queued_for_the_job(self):
        with self.assertRaises(StepFailed) as err:
            self._asserts(_Api(self._start(), refunds=[{"jobId": 7}]))
        self.assertIn("refund", str(err.exception))

    def test_post_asserts_fail_without_the_booked_to_cancelled_transition(self):
        with self.assertRaises(StepFailed):
            self._asserts(_Api(self._start(), history=[{"fromStatus": "Booked", "toStatus": "Requested"}]))


def _expect_error(desc, fn):
    try:
        res = fn()
    except StepFailed:
        return
    raise StepFailed("expected HTTP >= 400 for %s, got 2xx (%r)" % (desc, res))


class RunnerCleanupTests(unittest.TestCase):
    """run.py calls Flow.cleanup at the end of a run even when the run failed (no post-asserts ran)."""

    def _run(self, cleanup):
        import types
        from pathlib import Path

        from e2e import run as runner
        from e2e.lib.flow import Flow

        def failing_pre_roll(ctx):
            raise RuntimeError("pre-roll blew up")

        flow = Flow(id="cleanup_probe", title="probe", actors=("admin",), pre_roll=failing_pre_roll, cleanup=cleanup)
        args = types.SimpleNamespace(say=False, capture_sims=False, port=0, timeout=None)
        fake_server = mock.Mock()
        with mock.patch.multiple(runner, start_signal_server=lambda show, port: fake_server, write_report=lambda *a, **k: None):
            return runner.run_single_flow(
                flow, args, Path("/tmp/m.json"), {}, {}, Path("/tmp/e2e-cleanup-probe"), False, False
            )

    def test_cleanup_runs_after_a_failed_run_and_the_failure_is_still_reported(self):
        calls = []
        ok, err = self._run(lambda ctx: calls.append("cleanup"))
        self.assertFalse(ok)
        self.assertIn("pre-roll blew up", err)
        self.assertEqual(calls, ["cleanup"])

    def test_a_failing_cleanup_never_masks_the_runs_own_error(self):
        def boom(ctx):
            raise RuntimeError("restore failed")

        ok, err = self._run(boom)
        self.assertFalse(ok)
        self.assertIn("pre-roll blew up", err)
