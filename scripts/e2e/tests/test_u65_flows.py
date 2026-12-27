"""Stack-free tests for signin_session and profile_settings (plan 12 U6.5).

Kept apart from test_flows.py so U6.4 and U6.5 can be edited in parallel."""
import json
import re
import unittest
from pathlib import Path
from unittest import mock

from e2e import flows as flow_registry
from e2e.lib import REPO
from e2e.lib.flow import PersonaNeeds


class _Ctx:
    def __init__(self, data):
        self.data = data

    def token(self, role, index=0):
        return role


def _flow(flow_id):
    flow_registry.discover_flows()
    return flow_registry.REGISTRY[flow_id]


class DescriptorTests(unittest.TestCase):
    def test_both_flows_are_registered_in_the_tour(self):
        for flow_id in ("signin_session", "profile_settings"):
            flow = _flow(flow_id)
            self.assertEqual(flow.actors, ("homeowner", "tradie"))
            self.assertEqual(flow.personas, PersonaNeeds(1, 1, 1))
            self.assertIn(flow_id, flow_registry.TOUR_ORDER)

    def test_dart_waits_only_for_keys_the_pre_roll_provides(self):
        scenes = (REPO / "mobile/integration_test/scenes/u6_session_scenes.dart").read_text()
        waited = set(re.findall(r"waitData\(tester, '(\w+)'\)", scenes))
        sources = "".join(
            (Path(__file__).resolve().parents[1] / "flows" / name).read_text()
            for name in ("signin_session.py", "profile_settings.py")
        )
        self.assertTrue(waited)
        for key in waited:
            self.assertIn(f'"{key}":', sources)


class SigninAssertTests(unittest.TestCase):
    DATA = {"new_tradie_email": "new@fixo.test", "new_tradie_id": "n1", "unverified_email": "un@fixo.test"}

    def _run(self, lock_after):
        from e2e.flows import signin_session as mod

        wrong = []
        deactivated = []

        def http(method, url, body=None, **_):
            if body["email"] == "un@fixo.test":
                return 403, {"requiresVerification": True}
            wrong.append(body["password"])
            return (429 if len(wrong) >= lock_after else 401), {}

        def get(path, token=None):
            if path.startswith("/admin/users"):
                return {"items": [{"id": "u1", "email": "un@fixo.test"}]}
            return {"state": "incomplete" if token == "new-token" else "live"}

        with mock.patch.multiple(
            mod, http=http, get=get, login=lambda creds: "new-token", post=lambda *a, **k: None,
            deactivate_user=lambda uid, *a, **k: deactivated.append(uid),
        ):
            try:
                mod._post_asserts(_Ctx(dict(self.DATA)))
            finally:
                self.assertEqual(deactivated, ["n1", "u1"])

    def test_passes_when_the_fifth_wrong_password_locks(self):
        self._run(lock_after=5)

    def test_fails_and_still_cleans_up_when_lockout_never_happens(self):
        with self.assertRaises(Exception):
            self._run(lock_after=99)


class ProfileSettingsAssertTests(unittest.TestCase):
    def _run(self, saved_business):
        from e2e.flows import profile_settings as mod

        week = [{"weekday": d, "startTime": "08:00:00", "endTime": "18:00:00"} for d in range(7)]
        changed = [dict(s, startTime="09:00:00") if s["weekday"] == 1 else s for s in week]
        writes = []

        from e2e.lib.api import StepFailed

        def get(path, token=None):
            if path == "/tradie/schedule":
                return changed
            if path == "/profile":
                return {"id": token, "phoneNumber": f"{token}-phone", "businessName": saved_business,
                        "bankAccountVerified": True}
            if path == "/profile/homeowner":
                raise StepFailed("GET /profile/homeowner -> HTTP 404")
            return {"id": path}

        data = {
            "homeowner_phone": "homeowner-phone", "tradie_phone": "tradie-phone", "business_name": "Acme",
            "original_homeowner": json.dumps({"firstName": "H"}),
            "original_tradie": json.dumps({"firstName": "T"}),
            "original_schedule": json.dumps(week),
        }
        with mock.patch.multiple(
            mod, get=get, post=lambda path, token=None, body=None: writes.append((path, body)),
            _request=lambda method, path, token=None, body=None: writes.append((path, body)),
        ):
            try:
                mod._post_asserts(_Ctx(data))
            finally:
                self.assertEqual([w[0] for w in writes], ["/profile", "/profile", "/tradie/schedule"])
                self.assertEqual(writes[-1][1], {"schedule": week})

    def test_passes_and_restores(self):
        self._run("Acme")

    def test_fails_and_still_restores_when_empty_save_blanked_the_name(self):
        with self.assertRaises(Exception):
            self._run("")


if __name__ == "__main__":
    unittest.main()
