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

        patches = {"superadmin_token": lambda: "sa", "get": windows.get, "http": windows.http, **extra}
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
