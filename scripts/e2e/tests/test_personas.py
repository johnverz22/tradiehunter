"""Self-tests for the 13b tradie onboarding in scripts/e2e-personas.py (plan 12 U0.5).

No stack needed: `call` and `upload_credential` are replaced by a recorder that answers like the API.

    python3 -m unittest discover -s scripts/e2e/tests -t scripts -v
"""
import unittest
from unittest import mock

from e2e.lib.fabric import PERSONAS as P


class _FakeApi:
    """Records every call and answers the few reads onboarding makes."""

    def __init__(self, readiness="live", identity_verifies=True):
        self.calls = []
        self.readiness = readiness
        self.identity_verifies = identity_verifies
        self.next_cred = 100
        self.cred_types = {}
        self.bank = None
        self.schedule = []
        self.rates = []

    def upload(self, jwt, filename, cred_type, tag):
        self.next_cred += 1
        self.cred_types[self.next_cred] = cred_type
        self.calls.append(("UPLOAD", cred_type, self.next_cred))
        return self.next_cred

    def call(self, method, path, token=None, body=None, **_):
        self.calls.append((method, path, body))
        if method == "GET" and path == "/profile":
            return {"id": "u1", "firstName": "Qa", "lastName": "T", "isVerified": self.identity_verifies,
                    "bankAccountNumber": self.bank}
        if method == "PUT" and path == "/profile" and body and body.get("bankAccountNumber"):
            self.bank = body["bankAccountNumber"]
        if method == "GET" and path == "/tradie/rates":
            return [{"serviceId": 1, "hourlyRate": P.Decimal(r["hourlyRate"])} for r in self.rates]
        if method == "POST" and path == "/tradie/rates":
            self.rates = body["rates"]
        if method == "GET" and path == "/tradie/schedule":
            return list(self.schedule)
        if method == "POST" and path == "/tradie/schedule":
            self.schedule = body["schedule"]
        if method == "GET" and path == "/tradie/readiness":
            return {"state": self.readiness, "missing": ["hours"] if self.readiness != "live" else []}
        return None

    def paths(self, method=None):
        return [c[1] for c in self.calls if c[0] != "UPLOAD" and (method is None or c[0] == method)]


def _onboard(fake, gates):
    p = P.mk_persona("t1", "tradie", 1)
    with mock.patch.object(P, "call", fake.call), mock.patch.object(P, "upload_credential", fake.upload):
        P.onboard_tradie(p, "jwt", 1, "Plumber", "staff-token", "t1", gates)
    return p


class OnboardTradie(unittest.TestCase):
    def test_identity_is_uploaded_and_approved_and_names_credential_id(self):
        fake = _FakeApi()
        p = _onboard(fake, {"requiresLicence": False, "requiresInsurance": False})
        self.assertEqual(fake.cred_types[p["credentialId"]], "Identity")
        self.assertEqual(list(p["credentials"]), ["Identity"])
        self.assertTrue(p["verified"])

    def test_licence_is_approved_with_board_number_and_future_expiry(self):
        fake = _FakeApi()
        p = _onboard(fake, {"requiresLicence": True, "licenceBoard": "PGDB", "requiresInsurance": False})
        review = [c for c in fake.calls if c[0] == "POST" and c[1] == "/admin/credentials/%d/review" % p["credentials"]["License"]]
        self.assertEqual(len(review), 1)
        body = review[0][2]
        self.assertEqual(body["status"], "Approved")
        self.assertEqual(body["licenceBoard"], "PGDB")
        self.assertTrue(body["licenceNumber"])
        self.assertTrue(body["licenceExpiresOn"].endswith("T00:00:00"))
        self.assertEqual(p["licenceBoard"], "PGDB")

    def test_insurance_only_when_the_service_requires_it_and_with_an_expiry(self):
        fake = _FakeApi()
        p = _onboard(fake, {"requiresLicence": False, "requiresInsurance": True})
        self.assertNotIn("License", p["credentials"])
        review = [c for c in fake.calls if c[1] == "/admin/credentials/%d/review" % p["credentials"]["Insurance"]][0]
        self.assertIn("licenceExpiresOn", review[2])
        self.assertNotIn("licenceBoard", review[2])

    def test_a_service_with_no_board_still_gets_a_board_on_the_licence(self):
        fake = _FakeApi()
        p = _onboard(fake, {"requiresLicence": True, "licenceBoard": None, "requiresInsurance": False})
        self.assertTrue(p["licenceBoard"])  # the API refuses a licence approval with no board

    def test_bank_check_runs_after_the_bank_details_are_written(self):
        fake = _FakeApi()
        p = _onboard(fake, {})
        puts = [i for i, c in enumerate(fake.calls) if c[0] == "PUT" and c[2] and c[2].get("bankAccountNumber")]
        check = [i for i, c in enumerate(fake.calls) if c[1].endswith("/bank-verification")]
        self.assertEqual(len(puts), 1)
        self.assertEqual(len(check), 1)
        self.assertGreater(check[0], puts[0])  # PUT /profile clears the check, so it must come first
        self.assertEqual(fake.calls[check[0]][2]["verified"], True)
        self.assertTrue(p["bankVerified"])

    def test_weekly_hours_are_set_once_for_all_seven_days(self):
        fake = _FakeApi()
        _onboard(fake, {})
        self.assertEqual(len(fake.schedule), 7)
        self.assertEqual(sorted(s["weekday"] for s in fake.schedule), list(range(7)))

    def test_provisioning_stops_when_the_tradie_is_not_live(self):
        fake = _FakeApi(readiness="incomplete")
        with self.assertRaises(P.StepFailed) as ctx:
            _onboard(fake, {})
        self.assertIn("incomplete", str(ctx.exception))

    def test_provisioning_stops_when_identity_does_not_verify(self):
        fake = _FakeApi(identity_verifies=False)
        with self.assertRaises(P.StepFailed):
            _onboard(fake, {})

    def test_readiness_is_recorded_on_the_persona(self):
        p = _onboard(_FakeApi(), {})
        self.assertEqual(p["readiness"], "live")


class Helpers(unittest.TestCase):
    def test_future_expiry_is_a_later_utc_day_in_the_web_queue_format(self):
        from datetime import datetime, timezone
        value = P.future_expiry(30)
        parsed = datetime.strptime(value, "%Y-%m-%dT00:00:00").replace(tzinfo=timezone.utc)
        self.assertGreater(parsed, datetime.now(timezone.utc))

    def test_service_gates_reads_the_requested_service(self):
        rows = [{"id": 1, "requiresLicence": True, "licenceBoard": "PGDB", "requiresInsurance": False},
                {"id": 3, "requiresLicence": True, "licenceBoard": "EWRB", "requiresInsurance": True}]
        with mock.patch.object(P, "call", return_value=rows):
            self.assertEqual(P.service_gates("t", 3),
                             {"requiresLicence": True, "licenceBoard": "EWRB", "requiresInsurance": True})
            with self.assertRaises(P.StepFailed):
                P.service_gates("t", 99)

    def test_new_personas_carry_the_13b_fields(self):
        p = P.mk_persona("r", "tradie", 2)
        for key in ("credentials", "licenceBoard", "bankVerified", "readiness"):
            self.assertIn(key, p)


if __name__ == "__main__":
    unittest.main()
