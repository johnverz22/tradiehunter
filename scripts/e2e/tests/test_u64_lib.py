"""Stack-free tests for the shared helpers added for the admin flows (plan 12 U6.4, T1)."""
import os
import unittest
from unittest import mock

from e2e.lib import api


class SuperadminTests(unittest.TestCase):
    def test_defaults_match_the_persona_fabric(self):
        with mock.patch.dict(os.environ, {}, clear=False):
            os.environ.pop("FIXO_ADMIN_EMAIL", None)
            os.environ.pop("FIXO_ADMIN_PASSWORD", None)
            self.assertEqual(api.superadmin_creds(), ("admin@tradiehunter.nz", "Admin1!TH"))

    def test_env_overrides(self):
        with mock.patch.dict(os.environ, {"FIXO_ADMIN_EMAIL": "a@b.nz", "FIXO_ADMIN_PASSWORD": "pw"}):
            self.assertEqual(api.superadmin_creds(), ("a@b.nz", "pw"))

    def test_token_failure_names_the_env_vars(self):
        with mock.patch.object(api, "try_login", return_value=None):
            with self.assertRaises(api.Unreachable) as ctx:
                api.superadmin_token()
        self.assertIn("FIXO_ADMIN_EMAIL", str(ctx.exception))
        self.assertIn("FIXO_ADMIN_PASSWORD", str(ctx.exception))

    def test_token_success(self):
        with mock.patch.object(api, "try_login", return_value="jwt"):
            self.assertEqual(api.superadmin_token(), "jwt")


class InviteTokenTests(unittest.TestCase):
    def test_token_from_activation_link(self):
        body = '<a href="http://localhost:8090/staff/activate?token=QWJj_dEf-123&x=1">Set password</a>'
        self.assertEqual(api.invite_token_from(body), "QWJj_dEf-123")

    def test_url_encoded_token_is_decoded(self):
        self.assertEqual(api.invite_token_from("x?token=ab%2Bcd"), "ab+cd")

    def test_bare_token_fallback_picks_the_longest_base64url_word(self):
        body = "Hi there, your token:\n" + "A" * 30 + "\nshort-one-123"
        self.assertEqual(api.invite_token_from(body), "A" * 30)

    def test_no_token_fails(self):
        with self.assertRaises(api.StepFailed):
            api.invite_token_from("nothing useful here")


def _raw(subject, text):
    return {"Raw": {"Data": f"Subject: {subject}\r\nContent-Type: text/plain\r\n\r\n{text}"}}


class MailhogTests(unittest.TestCase):
    def _http(self, items):
        return mock.patch.object(api, "http", return_value=(200, {"items": items}))

    def test_messages_are_newest_first_subject_and_text(self):
        with self._http([_raw("You have been invited", "token=T1"), _raw("Other", "body")]):
            msgs = api.mailhog_messages("a@x.nz")
        self.assertEqual([m[0] for m in msgs], ["You have been invited", "Other"])
        self.assertIn("token=T1", msgs[0][1])

    def test_unreachable_returns_empty(self):
        with mock.patch.object(api, "http", return_value=(0, None)):
            self.assertEqual(api.mailhog_messages("a@x.nz"), [])

    def test_wait_returns_the_matching_message(self):
        with self._http([_raw("Welcome", "no"), _raw("You were INVITED", "yes token=ZZ")]):
            self.assertIn("token=ZZ", api.mailhog_wait("a@x.nz", "invited", timeout=1))

    def test_wait_times_out_with_a_clear_message(self):
        with self._http([_raw("Welcome", "no")]), mock.patch.object(api.time, "sleep"):
            with mock.patch.object(api.time, "time", side_effect=[0, 0, 100]):
                with self.assertRaises(api.StepFailed) as ctx:
                    api.mailhog_wait("a@x.nz", "invited", timeout=5)
        self.assertIn("invited", str(ctx.exception))


if __name__ == "__main__":
    unittest.main()
