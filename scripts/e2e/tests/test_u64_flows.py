"""Stack-free tests for the admin flows (plan 12 U6.4). One class per flow as each lands."""
import re
import unittest
from pathlib import Path
from unittest import mock

from e2e import flows as flow_registry
from e2e.lib import REPO
from e2e.lib.flow import PersonaNeeds

ADMIN_FLOWS = {
    "admin_users_flags": PersonaNeeds(0, 0, 1),
    "admin_ops": PersonaNeeds(0, 0, 1),
    "admin_payouts_refunds": PersonaNeeds(1, 1, 1),
    "admin_staff_invite": PersonaNeeds(0, 0, 1),
}


def _flow(flow_id):
    flow_registry.discover_flows()
    return flow_registry.REGISTRY[flow_id]


class _Ctx:
    def __init__(self, data=None):
        self.data = data or {}
        self.manifest = {}

    def token(self, role, index=0):
        return f"{role}-token"

    def persona(self, role, index=0):
        return {"userId": "staff-1"}


class DescriptorTests(unittest.TestCase):
    def test_admin_flows_are_admin_only_and_in_the_tour(self):
        for flow_id, needs in ADMIN_FLOWS.items():
            flow = _flow(flow_id)
            self.assertEqual(flow.actors, ("admin",), flow_id)
            self.assertEqual(flow.personas, needs, flow_id)
            self.assertIn(flow_id, flow_registry.TOUR_ORDER)
            self.assertTrue(flow.pre_roll and flow.post_asserts, flow_id)

    def test_every_data_key_the_web_scenes_wait_for_is_provided_by_the_pre_roll(self):
        for flow_id in ADMIN_FLOWS:
            web = (REPO / "web/e2e/flows" / f"{flow_id}.mjs").read_text()
            py = (Path(__file__).resolve().parents[1] / "flows" / f"{flow_id}.py").read_text()
            waited = set(re.findall(r"waitData\('(\w+)'\)", web))
            self.assertTrue(waited, flow_id)
            for key in waited:
                self.assertIn(f'"{key}":', py, f"{flow_id}: web waits for '{key}' but pre_roll never sets it")

    def test_every_declared_scene_exists_in_the_web_module(self):
        for flow_id in ADMIN_FLOWS:
            web = (REPO / "web/e2e/flows" / f"{flow_id}.mjs").read_text()
            for scene in _flow(flow_id).scenes:
                self.assertIn(f"scene('{scene}'", web, f"{flow_id}: scene '{scene}' not found")


class UsersFlagsPreRollTests(unittest.TestCase):
    def _run(self, flagged_ids, all_ids):
        from e2e.flows import admin_users_flags as mod

        flag = {"id": 1, "type": "Abuse", "counter": 3, "thresholdHit": True, "resolved": False}
        detail = {
            "isVerified": False,
            "flags": [flag],
            "tradieDetails": {"isOfferable": False, "eligibilityReasons": [{"code": "account_not_active"}]},
        }
        calls = iter([("tr-id", "tr"), ("ho-id", "ho")])
        reg = lambda *a, **k: (lambda r: (r[1], r[0]))(next(calls))  # noqa: E731  -> (token, id)

        def users(st, **params):
            return [{"id": i} for i in (flagged_ids if params.get("flaggedOnly") else all_ids)]

        with mock.patch.multiple(
            mod, register_verified_user=reg, post=lambda *a, **k: None,
            _detail=lambda st, uid: detail, _users=users,
        ):
            return mod._pre_roll(_Ctx())

    def test_passes_when_the_filter_works(self):
        data = self._run(["tr-id"], ["tr-id", "ho-id"])
        self.assertEqual(data["tradie_id"], "tr-id")
        self.assertEqual(data["reason_code"], "account_not_active")

    def test_a_stale_api_that_ignores_flaggedOnly_fails_by_name(self):
        with self.assertRaises(Exception) as err:
            self._run(["tr-id", "ho-id"], ["tr-id", "ho-id"])
        self.assertIn("flaggedOnly", str(err.exception))


class UsersFlagsCleanupTests(unittest.TestCase):
    def test_throwaway_accounts_are_deactivated_even_when_an_assert_fails(self):
        from e2e.flows import admin_users_flags as mod

        deactivated = []
        data = {
            "tradie_id": "tr-id", "tradie_email": "tr@fixo.test", "homeowner_id": "ho-id",
            "prefix": "p", "reactivate_note": mod.REACTIVATE_NOTE,
        }
        with mock.patch.multiple(
            mod, try_login=lambda *a, **k: None,  # tradie cannot sign in -> first assert fails
            deactivate_user=lambda uid, st, reason="": deactivated.append(uid),
        ):
            with self.assertRaises(Exception):
                mod._post_asserts(_Ctx(data))
        self.assertEqual(deactivated, ["tr-id", "ho-id"])


class OpsPreRollTests(unittest.TestCase):
    def _pre_roll(self, board=72, validity=96):
        from e2e.flows import admin_ops as mod

        with mock.patch.multiple(
            mod, pin_platform=lambda ctx: None, superadmin_token=lambda: "sa", get=lambda path, token=None: {"boardWindowHours": board, "validityHours": validity},
        ):
            return mod._pre_roll(_Ctx())

    def test_new_values_always_differ_from_the_originals_and_stay_in_range(self):
        for board, validity in ((72, 96), (48, 96), (50, 97), (720, 720)):
            data = self._pre_roll(board, validity)
            self.assertNotEqual(int(data["new_board"]), board)
            self.assertNotEqual(int(data["new_validity"]), validity)
            self.assertNotEqual(int(data["staff_board"]), board)
            for key in ("new_board", "new_validity", "staff_board"):
                self.assertTrue(1 <= int(data[key]) <= 720, (key, data[key]))
            self.assertEqual((int(data["orig_board"]), int(data["orig_validity"])), (board, validity))

    def test_a_missing_superadmin_fails_before_any_scene(self):
        from e2e.flows import admin_ops as mod

        def no_superadmin():
            raise RuntimeError("cannot log in as superadmin - set FIXO_ADMIN_EMAIL / FIXO_ADMIN_PASSWORD")

        with mock.patch.multiple(mod, pin_platform=lambda ctx: None, superadmin_token=no_superadmin, get=lambda *a, **k: {"boardWindowHours": 1, "validityHours": 1}):
            with self.assertRaises(RuntimeError) as err:
                mod._pre_roll(_Ctx())
        self.assertIn("FIXO_ADMIN_EMAIL", str(err.exception))


class OpsRestoreTests(unittest.TestCase):
    def test_windows_are_restored_even_when_an_assert_fails(self):
        from e2e.flows import admin_ops as mod

        restored = []
        state = {"boardWindowHours": 99, "validityHours": 99}

        def fake_http(method, url, body=None, token=None, **kw):
            if method == "PUT" and token == "sa" and body in ({"boardWindowHours": 72, "validityHours": 96},):
                state.update(body)
                restored.append(body)
                return 200, {}
            return 500, {}  # the first staff PUT is "403 expected" -> this makes the assert fail

        data = {"orig_board": "72", "orig_validity": "96", "new_board": "48", "new_validity": "97", "staff_board": "50"}
        with mock.patch.multiple(mod, superadmin_token=lambda: "sa", http=fake_http, get=lambda path, token=None: dict(state)):
            with self.assertRaises(Exception):
                mod._post_asserts(_Ctx(data))
        self.assertEqual(restored, [{"boardWindowHours": 72, "validityHours": 96}])


class PayoutsHelperTests(unittest.TestCase):
    def test_other_bank_number_is_valid_and_different(self):
        from e2e.flows.admin_payouts_refunds import other_bank_number

        pattern = re.compile(r"^\d{2}-\d{4}-\d{7}-\d{2,3}$")
        for current in (None, "12-3456-7890123-00", "02-0500-0000042-00"):
            new = other_bank_number(current, stamp=42)
            self.assertRegex(new, pattern)
            self.assertNotEqual(new, current)

    def test_money_accepts_only_2dp_strings(self):
        from decimal import Decimal

        from e2e.flows.admin_payouts_refunds import money

        self.assertEqual(money("12.50"), Decimal("12.50"))
        self.assertEqual(money("0.00"), Decimal("0"))
        for bad in (12.5, "12.5", "12", None, "abc.de"):
            self.assertIsNone(money(bad), bad)

    def test_commission_mirrors_the_backend_rounding(self):
        from decimal import Decimal

        from e2e.flows.admin_payouts_refunds import expected_commission

        self.assertEqual(expected_commission(Decimal("170"), Decimal("10")), Decimal("17.00"))
        self.assertEqual(expected_commission(Decimal("0.05"), Decimal("50")), Decimal("0.03"))  # midpoint away from zero
        self.assertEqual(expected_commission(Decimal("123.45"), Decimal("12.5")), Decimal("15.43"))

    def test_form_body_has_text_parts_and_skips_none(self):
        from e2e.lib.api import form_body

        body = form_body({"FinalAmount": "0.00", "TransferReference": None, "Note": "x"}, "B").decode()
        self.assertIn('name="FinalAmount"\r\n\r\n0.00\r\n', body)
        self.assertNotIn("TransferReference", body)
        self.assertTrue(body.endswith("--B--\r\n"))


def _payout_data(**over):
    d = {
        "job_id": "7", "tradie_id": "tr-id", "payout_id": "p-1", "orig_bank_number": "12-3456-7890123-00",
        "gross": "170", "commission": "17.00", "commission_percent": "10", "net": "153.00",
        "final_amount": "170", "labour_amount": "170",
        "earn_period": "2026-11-29T11:00:00Z", "earn_processed": "0.00", "earn_pending": "200.00",
        "batch_id": "", "refund_rows": "0",
    }
    d.update(over)
    return d


class PayoutsAssertTests(unittest.TestCase):
    def _earnings(self, after, data):
        from e2e.flows import admin_payouts_refunds as mod

        with mock.patch.object(mod, "get", lambda path, token=None: after):
            mod._assert_earnings("tr", data)

    def test_earnings_move_by_exactly_the_net(self):
        self._earnings({"periodStartUtc": "2026-11-29T11:00:00Z", "processedNet": "153.00", "pendingNet": "47.00"}, _payout_data())
        with self.assertRaises(Exception):
            self._earnings({"periodStartUtc": "2026-11-29T11:00:00Z", "processedNet": "153.01", "pendingNet": "47.00"}, _payout_data())
        with self.assertRaises(Exception):
            self._earnings({"periodStartUtc": "2026-11-29T11:00:00Z", "processedNet": "153.00", "pendingNet": "47.5"}, _payout_data())

    def test_a_week_rollover_only_needs_the_net_covered(self):
        self._earnings({"periodStartUtc": "2026-12-06T11:00:00Z", "processedNet": "153.00", "pendingNet": "47.00"}, _payout_data())

    def test_money_checks_gross_commission_and_net(self):
        from e2e.flows import admin_payouts_refunds as mod

        mod._assert_money(_payout_data())
        for bad in ({"final_amount": "171"}, {"commission": "17.01"}, {"net": "153.01"}, {"final_amount": "None"}):
            with self.assertRaises(Exception, msg=bad):
                mod._assert_money(_payout_data(**bad))


class PayoutsCleanupTests(unittest.TestCase):
    def test_bank_check_is_restored_even_when_an_assert_fails(self):
        from e2e.flows import admin_payouts_refunds as mod

        restored = []
        ctx = _Ctx(_payout_data())
        with mock.patch.multiple(
            mod,
            _find_payout=lambda st, job: {"id": "p-1"},  # still pending -> first assert fails
            _restore_bank=lambda tr, st, tid, num: restored.append((tid, num)),
        ):
            with self.assertRaises(Exception):
                mod._post_asserts(ctx)
        self.assertEqual(restored, [("tr-id", "12-3456-7890123-00")])

    def test_restore_puts_the_number_back_then_re_verifies(self):
        from e2e.flows import admin_payouts_refunds as mod

        state = {"firstName": "T", "lastName": "R", "phoneNumber": "021", "bankAccountNumber": "02-0500-0000042-00", "bankAccountVerified": False}
        calls = []

        def fake_http(method, url, body=None, token=None, **kw):
            calls.append((method, url.rsplit("/api", 1)[-1], token))
            if method == "PUT":
                state["bankAccountNumber"] = body["bankAccountNumber"]
                state["bankAccountVerified"] = False
                return 204, None
            state["bankAccountVerified"] = body["verified"]
            return 204, None

        with mock.patch.multiple(mod, http=fake_http, get=lambda path, token=None: dict(state)):
            mod._restore_bank("tr", "st", "tr-id", "12-3456-7890123-00")
        self.assertEqual([c[0] for c in calls], ["PUT", "POST"])
        self.assertTrue(calls[1][1].endswith("/admin/applications/tr-id/bank-verification"))
        self.assertEqual(calls[1][2], "st")
        self.assertEqual(state["bankAccountNumber"], "12-3456-7890123-00")
        self.assertTrue(state["bankAccountVerified"])

    def test_a_pre_roll_failure_after_the_bank_edit_restores_it(self):
        from e2e.flows import admin_payouts_refunds as mod

        restored = []
        payout = {"id": "p-1", "status": "Pending", "hasBankDetails": True, "bankAccountVerified": True}

        def fake_get(path, token=None):
            if path == "/profile":
                return {"id": "tr-id", "bankAccountNumber": "12-3456-7890123-00", "bankAccountVerified": True}
            if path == "/tradie/earnings":
                return {"processedNet": "0.00", "pendingNet": "0.00", "periodStartUtc": "x"}
            return {}

        def no_clear(desc, fn, timeout=None):
            if "cleared" in desc:
                raise RuntimeError("queue row still verified")  # the A7 clear never showed
            return fn()

        with mock.patch.multiple(
            mod, pin_platform=lambda ctx: None, post=lambda *a, **k: None, get=fake_get, poll=no_clear,
            _book_with_tradie=lambda *a: 7, _complete_job=lambda *a: None,
            _find_payout=lambda st, job: payout, _put_bank_number=lambda tr, n: None,
            _restore_bank=lambda tr, st, tid, num: restored.append((tid, num)),
        ):
            with self.assertRaises(RuntimeError):
                mod._pre_roll(_Ctx())
        self.assertEqual(restored, [("tr-id", "12-3456-7890123-00")])


def _pending_http(method, url, body=None, token=None, timeout=15):
    """Fake API: the invite is accepted (200); both sign-in routes answer the pending-invite refusal."""
    if "/auth/" in url:
        return 401, {"code": "invite_pending",
                     "message": "This invite hasn't been accepted yet. Use the link in your invite email."}
    return 200, {}


class StaffInviteHelperTests(unittest.TestCase):
    def test_throwaway_identity_is_never_the_persona_and_meets_password_rules(self):
        from e2e.flows.admin_staff_invite import staff_identity

        who = staff_identity(1733200000123)
        self.assertRegex(who["email"], r"^e2e\.staff\.\d+@fixo\.test$")
        pw = who["password"]
        self.assertGreaterEqual(len(pw), 8)
        for rule in (r"[A-Z]", r"[a-z]", r"\d", r"[^A-Za-z0-9]"):
            self.assertRegex(pw, rule)
        self.assertNotEqual(staff_identity(1)["email"], staff_identity(2)["email"])

    def test_activation_path_is_read_from_the_email_link(self):
        from e2e.flows.admin_staff_invite import activation_path

        body = "Open https://admin.fixo.test/staff/activate?token=abc_DEF-123 within 24 hours."
        self.assertEqual(activation_path(body), "/staff/activate")
        self.assertEqual(activation_path("token only: abc_DEF-123"), "")


class StaffInviteContractTests(unittest.TestCase):
    MSG = "This invite hasn't been accepted yet. Use the link in your invite email."

    def test_pending_invite_refusal_accepts_only_the_exact_answer(self):
        from e2e.flows.admin_staff_invite import pending_invite_refusal as check

        self.assertIsNone(check(401, {"code": "invite_pending", "message": self.MSG}))
        self.assertIn("expected 401", check(200, {}))
        self.assertIn("code", check(401, {"code": "use_google_sign_in", "message": self.MSG}))
        self.assertIn("message", check(401, {"code": "invite_pending", "message": "Account is deactivated."}))
        self.assertIn("code", check(401, "not json"))

    def test_audit_rows_keeps_only_rows_for_the_entity(self):
        from e2e.flows import admin_staff_invite as mod

        items = [{"entityId": "u1", "action": "staff.invite"}, {"entityId": "u2", "action": "staff.invite"}]
        with mock.patch.object(mod, "get", lambda path, token=None: {"items": items}):
            self.assertEqual(mod.audit_rows("sa", "staff.invite", "u1"), [items[0]])
            self.assertEqual(mod.audit_rows("sa", "staff.invite", "none"), [])

    def _audit(self, invite_rows, activate_rows):
        from e2e.flows import admin_staff_invite as mod

        def fake_get(path, token=None):
            return {"items": invite_rows if "staff.invite" in path else activate_rows}

        return mock.patch.object(mod, "get", fake_get), mod

    def test_invite_audit_passes_with_the_right_rows(self):
        invite = {"entityId": "u1", "entityType": "ApplicationUser", "userId": "super-1",
                  "newValues": '{"Email":"a@fixo.test","Role":"Staff"}'}
        patch, mod = self._audit([invite], [{"entityId": "u1", "userId": "u1"}])
        with patch:
            mod.assert_invite_audit("sa", "u1", "a@fixo.test")

    def test_invite_audit_fails_by_name_when_a_row_is_missing_or_has_the_wrong_actor(self):
        from e2e.lib.api import StepFailed

        invite = {"entityId": "u1", "entityType": "ApplicationUser", "userId": "super-1",
                  "newValues": '{"Email":"a@fixo.test","Role":"Staff"}'}
        activate = {"entityId": "u1", "userId": "u1"}
        cases = {
            "staff.invite": ([], [activate]),
            "staff.activate": ([invite], []),
            "actor should be the superadmin": ([{**invite, "userId": "u1"}], [activate]),
            "carry the email": ([{**invite, "newValues": "{}"}], [activate]),
            "invitee": ([invite], [{**activate, "userId": "super-1"}]),
        }
        for needle, (inv, act) in cases.items():
            patch, mod = self._audit(inv, act)
            with patch, self.assertRaises(StepFailed, msg=needle) as cm:
                mod.assert_invite_audit("sa", "u1", "a@fixo.test")
            self.assertIn(needle, str(cm.exception))

    def test_post_asserts_check_the_audit_rows_and_still_clean_up(self):
        from e2e.flows import admin_staff_invite as mod
        from e2e.lib.api import StepFailed

        deactivated, quotes = [], {"boardWindowHours": 72, "validityHours": 72}
        data = {
            "staff_email": "e2e.staff.1@fixo.test", "staff_password": "E2e!Staff000001",
            "staff_user_id": "new-id", "invite_token": "tok", "activation_path": "/staff/activate",
        }

        def fake_get(path, token=None):
            if path.startswith("/admin/audit-logs"):
                return {"items": []}  # no audit rows at all
            if path.startswith("/admin/settings/quotes"):
                return quotes
            return {"isActive": True}

        def fake_http(method, url, body=None, token=None, timeout=15):
            if url.endswith("/admin/staff/set-password"):
                return 400, {}
            if url.endswith("/admin/settings/quotes") or url.endswith("/admin/staff/invite") and token == "new-tok":
                return 403, {}
            if url.endswith("/admin/staff/invite"):
                return (400, {}) if "not-an-email" in str(body) else (409, {})
            return 200, {}

        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", http=fake_http, get=fake_get,
            try_login=lambda *a: "new-tok",
            deactivate_user=lambda uid, st, reason="": deactivated.append(uid),
        ), mock.patch.object(mod, "_cleanup", lambda sa, st, uid, email, pw: deactivated.append(uid)):
            with self.assertRaises(StepFailed) as cm:
                mod._post_asserts(_Ctx(data))
        self.assertIn("staff.invite audit row", str(cm.exception))
        self.assertEqual(deactivated, ["new-id"])

    def test_pre_roll_fails_and_cleans_up_when_the_email_links_to_another_page(self):
        from e2e.flows import admin_staff_invite as mod
        from e2e.lib.api import StepFailed

        deactivated = []
        body = "Open https://admin.fixo.test/set-password?token=abc_DEF-123 within 24 hours."
        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", http=_pending_http,
            _user_id=lambda st, email: "new-id",
            get=lambda path, token=None: {"role": "Staff", "isActive": False},
            try_login=lambda *a: None, mailhog_wait=lambda *a, **k: body,
            deactivate_user=lambda uid, st, reason="": deactivated.append(uid),
        ):
            with self.assertRaises(StepFailed) as cm:
                mod._pre_roll(_Ctx())
        self.assertIn("/staff/activate", str(cm.exception))
        self.assertEqual(deactivated, ["new-id"])

    def test_pre_roll_fails_when_a_pending_invite_gets_the_deactivated_message(self):
        from e2e.flows import admin_staff_invite as mod
        from e2e.lib.api import StepFailed

        deactivated = []

        def http(method, url, body=None, token=None, timeout=15):
            if "/auth/" in url:
                return 401, {"message": "Account is deactivated."}
            return 200, {}

        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", http=http, _user_id=lambda st, email: "new-id",
            get=lambda path, token=None: {"role": "Staff", "isActive": False}, try_login=lambda *a: None,
            deactivate_user=lambda uid, st, reason="": deactivated.append(uid),
        ):
            with self.assertRaises(StepFailed) as cm:
                mod._pre_roll(_Ctx())
        self.assertIn("/auth/login", str(cm.exception))
        self.assertEqual(deactivated, ["new-id"])

    def test_pre_roll_returns_the_activation_path_the_scene_opens(self):
        from e2e.flows import admin_staff_invite as mod

        body = "Open https://admin.fixo.test/staff/activate?token=abc_DEF-123 within 24 hours."
        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", http=_pending_http, _user_id=lambda st, email: "new-id",
            get=lambda path, token=None: {"role": "Staff", "isActive": False}, try_login=lambda *a: None,
            mailhog_wait=lambda *a, **k: body, deactivate_user=lambda *a, **k: None,
        ):
            data = mod._pre_roll(_Ctx())
        self.assertEqual(data["activation_path"], "/staff/activate")
        self.assertEqual(data["invite_token"], "abc_DEF-123")


class StaffInviteCleanupTests(unittest.TestCase):
    def test_a_pre_roll_failure_after_the_invite_deactivates_the_throwaway(self):
        from e2e.flows import admin_staff_invite as mod

        deactivated = []

        def fake_get(path, token=None):
            if path.startswith("/admin/users?"):
                return {"items": [{"id": "new-id", "email": "x"}]}
            return {"role": "Staff", "isActive": False}

        def no_mail(*a, **k):
            raise RuntimeError("no MailHog message")

        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", http=_pending_http,
            _user_id=lambda st, email: "new-id", get=fake_get, try_login=lambda *a: None,
            mailhog_wait=no_mail, deactivate_user=lambda uid, st, reason="": deactivated.append(uid),
        ):
            with self.assertRaises(RuntimeError):
                mod._pre_roll(_Ctx())
        self.assertEqual(deactivated, ["new-id"])

    def test_the_throwaway_is_deactivated_even_when_an_assert_fails(self):
        from e2e.flows import admin_staff_invite as mod

        deactivated = []
        data = {
            "staff_email": "e2e.staff.1@fixo.test", "staff_password": "E2e!Staff000001",
            "staff_user_id": "new-id", "invite_token": "tok", "activation_path": "/staff/activate",
        }
        logins = iter([None, None])  # cannot sign in after accept -> first assert fails; then cleanup check

        with mock.patch.multiple(
            mod, superadmin_token=lambda: "sa", try_login=lambda *a: next(logins),
            get=lambda path, token=None: {"isActive": False},
            deactivate_user=lambda uid, st, reason="": deactivated.append((uid, reason)),
        ):
            with self.assertRaises(Exception):
                mod._post_asserts(_Ctx(data))
        self.assertEqual(deactivated, [("new-id", mod.DEACTIVATE_REASON)])


if __name__ == "__main__":
    unittest.main()
