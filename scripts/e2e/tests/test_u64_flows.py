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
            mod, superadmin_token=lambda: "sa", get=lambda path, token=None: {"boardWindowHours": board, "validityHours": validity},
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

        with mock.patch.multiple(mod, superadmin_token=no_superadmin, get=lambda *a, **k: {"boardWindowHours": 1, "validityHours": 1}):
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


if __name__ == "__main__":
    unittest.main()
