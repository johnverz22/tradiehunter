"""Unit tests for the U2 flow descriptor, registry, persona sizing, and CLI."""
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from e2e import flows as flow_registry
from e2e import run as flow_runner
from e2e.lib import fabric, sims
from e2e.lib.flow import Flow, PersonaNeeds


class FlowDescriptorTests(unittest.TestCase):
    def test_validates_id_and_actors(self):
        with self.assertRaises(ValueError):
            Flow(id="bad-id", title="Bad", actors=("homeowner",))
        with self.assertRaises(ValueError):
            Flow(id="empty", title="Empty", actors=())
        with self.assertRaises(ValueError):
            Flow(id="dup", title="Dup", actors=("homeowner", "homeowner"))
        with self.assertRaises(ValueError):
            Flow(id="unknown", title="Unknown", actors=("staff",))

    def test_defaults_done_signals_and_mobile_actors(self):
        f = Flow(id="sample", title="Sample", actors=("homeowner", "admin"))
        self.assertEqual(f.mobile_actors, ("homeowner",))
        self.assertTrue(f.has_admin)
        self.assertEqual(f.expected_done_signals, ("homeowner_done", "admin_done"))

    def test_persona_needs_merge_takes_max(self):
        merged = PersonaNeeds.merge([
            PersonaNeeds(homeowners=1, tradies=0, staff=0),
            PersonaNeeds(homeowners=1, tradies=2, staff=1),
        ])
        self.assertEqual(merged, PersonaNeeds(homeowners=1, tradies=2, staff=1))
        self.assertEqual(merged.required_roles(), ("homeowner", "tradie", "staff"))


class RegistryTests(unittest.TestCase):
    def setUp(self):
        self._orig_registry = dict(flow_registry.REGISTRY)
        self._orig_discovered = flow_registry._DISCOVERED
        flow_registry.REGISTRY.clear()
        flow_registry._DISCOVERED = True

    def tearDown(self):
        flow_registry.REGISTRY.clear()
        flow_registry.REGISTRY.update(self._orig_registry)
        flow_registry._DISCOVERED = self._orig_discovered

    def test_tour_order_and_filtering(self):
        f_a = flow_registry.register(Flow(id="booking_hourly", title="Hourly", actors=("homeowner", "tradie")))
        f_b = flow_registry.register(Flow(id="signup_homeowner", title="Signup", actors=("homeowner",)))
        f_parked = flow_registry.register(
            Flow(id="booking_no_show", title="No show", actors=("homeowner",), parked="R4")
        )

        # --tour follows TOUR_ORDER and excludes parked flows.
        tour = flow_registry.resolve_flows(tour=True)
        self.assertEqual([f.id for f in tour], ["signup_homeowner", "booking_hourly"])

        # --skip and --only filter cleanly.
        self.assertEqual(
            [f.id for f in flow_registry.resolve_flows(tour=True, skip=["signup_homeowner"])],
            ["booking_hourly"],
        )
        self.assertEqual(
            [f.id for f in flow_registry.resolve_flows(run_all=True, only=["booking_hourly"])],
            ["booking_hourly"],
        )
        # Explicit request can still select a parked flow by name.
        self.assertEqual([f.id for f in flow_registry.resolve_flows(["booking_no_show"])], [f_parked.id])
        self.assertEqual(flow_registry.get_flow("signup_homeowner"), f_b)
        self.assertEqual(flow_registry.get_flow("booking_hourly"), f_a)


class SizingAndSimsTests(unittest.TestCase):
    def test_load_manifest_min_counts(self):
        with tempfile.TemporaryDirectory() as td:
            p = Path(td) / "manifest.json"
            p.write_text(json.dumps({
                "schemaVersion": 1,
                "personas": [
                    {"role": "homeowner", "email": "h@e.nz", "password": "pw"},
                    {"role": "tradie", "email": "t1@e.nz", "password": "pw"},
                ],
            }))
            m = fabric.load_manifest(p, required_roles=("homeowner", "tradie"), min_counts={"homeowner": 1, "tradie": 1})
            self.assertEqual(m["schemaVersion"], 1)
            with self.assertRaises(SystemExit):
                fabric.load_manifest(p, required_roles=("homeowner", "tradie"), min_counts={"tradie": 2})

    def test_pick_simulators_for_single_and_admin_only(self):
        with mock.patch.object(sims, "booted_simulators", return_value=[("iPhone 16", "UDID-1")]):
            self.assertEqual(sims.pick_simulators_for(("admin",)), {})
            self.assertEqual(sims.pick_simulators_for(("homeowner",)), {"homeowner": "UDID-1"})
            self.assertEqual(sims.pick_simulators_for(("tradie", "admin")), {"tradie": "UDID-1"})


class CliTests(unittest.TestCase):
    def test_parser_accepts_section_3_flags(self):
        args = flow_runner.build_parser().parse_args([
            "--tour", "--skip", "a,b", "--only", "c", "--record", "--capture-sims",
            "--manifest", "/tmp/m.json", "--keep-accounts", "--only-preflight",
            "--fail-fast", "--retry", "2", "--timeout", "120", "--pace", "4", "--theme", "dark",
        ])
        self.assertTrue(args.tour)
        self.assertTrue(args.record)
        self.assertTrue(args.capture_sims)
        self.assertTrue(args.keep_accounts)
        self.assertTrue(args.only_preflight)
        self.assertTrue(args.fail_fast)
        self.assertEqual(args.retry, 2)
        self.assertEqual(args.timeout, 120)
        self.assertEqual(args.pace, 4.0)
        self.assertEqual(args.theme, "dark")


class BookingHourlyDirectFlowTests(unittest.TestCase):
    def test_discovered_and_registered(self):
        flows = flow_registry.discover_flows(force=True)
        self.assertIn("booking_hourly_direct", flows)
        f = flows["booking_hourly_direct"]
        self.assertEqual(f.actors, ("homeowner", "tradie"))
        self.assertEqual(f.personas, PersonaNeeds(homeowners=1, tradies=1, staff=1))
        self.assertIsNotNone(f.pre_roll)
        self.assertIsNotNone(f.post_asserts)

    def test_pre_roll_and_post_asserts(self):
        from decimal import Decimal
        from e2e.flows import booking_hourly_direct as mod
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        manifest = {
            "schemaVersion": 1,
            "serviceId": 3,
            "personas": [
                {"role": "homeowner", "email": "h@e.nz", "password": "pw"},
                {"role": "tradie", "email": "t@e.nz", "password": "pw"},
                {"role": "staff", "email": "s@e.nz", "password": "pw"},
            ],
        }
        ctx = FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/manifest.json"),
            manifest=manifest,
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("homeowner", 0): "ho-tok", ("tradie", 0): "tr-tok", ("staff", 0): "st-tok"},
        )

        with mock.patch.object(mod, "post", side_effect=[None, {"id": 42}]) as m_post, \
             mock.patch.object(mod, "get", return_value={"id": "tr-uid-1"}):
            data = mod._pre_roll(ctx)
        self.assertEqual(data, {"job": "42", "tradie_id": "tr-uid-1"})
        self.assertEqual(m_post.call_args_list[0].args[0], "/profile/availability")
        self.assertEqual(m_post.call_args_list[1].args[2]["serviceId"], 3)

        ctx.data.update(data)
        job_payload = {
            "id": 42,
            "status": "Booked",
            "flowVersion": 2,
            "matchedTradieId": "tr-uid-1",
            "matchedTradieName": "Test Tradie",
            "hourlyRate": Decimal("95.00"),
        }
        admin_payload = {
            "statusHistory": [
                {"fromStatus": "Requested", "toStatus": "Booked", "changedAtUtc": "2026-12-02T01:01:00Z"},
            ],
            "offers": [{"tradieId": "tr-uid-1", "response": "Accepted"}],
        }
        with mock.patch("e2e.lib.asserts.get", return_value=job_payload), \
             mock.patch.object(mod, "get", return_value=admin_payload):
            mod._post_asserts(ctx)


class BookingDisputeFlowTests(unittest.TestCase):
    def test_discovered_and_registered(self):
        flows = flow_registry.discover_flows(force=True)
        self.assertIn("booking_dispute", flows)
        f = flows["booking_dispute"]
        self.assertEqual(f.actors, ("homeowner", "tradie", "admin"))
        self.assertEqual(f.personas, PersonaNeeds(homeowners=1, tradies=1, staff=1))
        self.assertIsNotNone(f.pre_roll)
        self.assertIsNotNone(f.post_asserts)

    def test_pre_roll_and_post_asserts(self):
        from e2e.flows import booking_dispute as mod
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        manifest = {
            "schemaVersion": 1,
            "serviceId": 2,
            "personas": [
                {"role": "homeowner", "email": "h@e.nz", "password": "pw"},
                {"role": "tradie", "email": "t@e.nz", "password": "pw"},
                {"role": "staff", "email": "s@e.nz", "password": "pw"},
            ],
        }
        ctx = FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/manifest.json"),
            manifest=manifest,
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("homeowner", 0): "ho-tok", ("tradie", 0): "tr-tok", ("staff", 0): "st-tok"},
        )

        get_side_effects = [
            {"id": "ho-uid-1"},
            {"id": "tr-uid-1"},
        ]
        post_side_effects = [
            None,           # availability
            {"id": 99},     # POST /jobs
            {"id": 501},    # POST /jobs/99/request
            None,           # respond Accepted
            None,           # chat ho->tr
            None,           # chat tr->ho
            None,           # check-in
        ]
        with mock.patch.object(mod, "pin_platform"), \
             mock.patch.object(mod, "get", side_effect=get_side_effects), \
             mock.patch.object(mod, "post", side_effect=post_side_effects), \
             mock.patch.object(mod, "upload_photo", return_value=[{"id": 1}]), \
             mock.patch.object(mod, "poll", return_value=True), \
             mock.patch.object(mod, "expect_http_error") as m_neg:
            data = mod._pre_roll(ctx)

        self.assertEqual(data, {"job": "99", "tradie_id": "tr-uid-1", "homeowner_id": "ho-uid-1"})
        m_neg.assert_called_once()

        ctx.data.update(data)
        dispute_payload = {"flagReason": "Poor Quality", "disputeStatus": "Resolved"}
        reviews_payload = {"items": [{"rating": 5}, {"rating": 5}]}
        mh_bytes = json.dumps({"items": [{"ID": "msg-1"}]}).encode("utf-8")

        class _Resp:
            def __enter__(self):
                return self

            def __exit__(self, *args):
                return False

            def read(self):
                return mh_bytes

        with mock.patch.object(mod, "get", side_effect=[dispute_payload, reviews_payload]), \
             mock.patch.object(mod, "assert_audit_trail") as m_audit, \
             mock.patch.object(mod.urllib.request, "urlopen", return_value=_Resp()):
            mod._post_asserts(ctx)
        m_audit.assert_called_once_with(99, "st-tok", flow=2, markers=("Hi tradie", "On my way"))


class TradieProfileSetupFlowTests(unittest.TestCase):
    def test_pre_roll_and_post_asserts_clean_up_fresh_tradie(self):
        from e2e.flows import tradie_profile_setup as mod
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        ctx = FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/m.json"),
            manifest={"serviceId": 1, "personas": []},
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("staff", 0): "st-tok"},
        )

        with mock.patch.object(mod, "register_verified_user", return_value=("tr-tok", "uid-setup")), \
             mock.patch.object(mod, "get", return_value={"state": "incomplete"}):
            data = mod._pre_roll(ctx)

        self.assertEqual(data["tradie_user_id"], "uid-setup")
        self.assertEqual(data["tradie_password"], mod.FRESH_PASSWORD)

        ctx.data.update(data)
        with mock.patch.object(mod, "login", return_value="tr-tok"), \
             mock.patch.object(mod, "get", side_effect=[
                 {"state": "waiting_for_review"},
                 {"address": "1 Queen Street, Auckland Central, Auckland", "isGstRegistered": True, "businessName": "Setup Plumbing Ltd"},
             ]), \
             mock.patch.object(mod, "deactivate_user") as m_deact:
            mod._post_asserts(ctx)

        m_deact.assert_called_once_with("uid-setup", "st-tok", reason="tradie_profile_setup cleanup")


class TradieVerificationFlowTests(unittest.TestCase):
    def test_pre_roll_checks_13b_rules_and_post_asserts_clean_up(self):
        from e2e.flows import tradie_verification as mod
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        ctx = FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/m.json"),
            manifest={"serviceId": 1, "tradeType": "Plumber", "personas": []},
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("staff", 0): "st0-tok", ("staff", 1): "st1-tok"},
        )

        with mock.patch.object(mod, "register_verified_user", return_value=("tr-tok", "uid-verify")), \
             mock.patch.object(mod, "http", side_effect=[
                 (200, {}),   # PUT /profile
                 (400, {}),   # bare License approve -> 400
                 (400, {}),   # reject `other` without note -> 400
                 (409, {}),   # staff[0] claim while staff[1] holds -> 409
             ]), \
             mock.patch.object(mod, "post", side_effect=[None, None, None]), \
             mock.patch.object(mod, "upload_credential", side_effect=[101, 102, 103]):
            data = mod._pre_roll(ctx)

        self.assertEqual(data["tradie_user_id"], "uid-verify")
        ctx.data.update(data)
        with mock.patch.object(mod, "login", return_value="tr-tok"), \
             mock.patch.object(mod, "get", side_effect=[
                 {"isVerified": True},
                 {"state": "live"},
             ]), \
             mock.patch.object(mod, "deactivate_user") as m_deact:
            mod._post_asserts(ctx)

        m_deact.assert_called_once_with("uid-verify", "st0-tok", reason="tradie_verification cleanup")


class TourCompositionTests(unittest.TestCase):
    def test_tour_composes_registered_flows_in_contract_order(self):
        from e2e.flows import resolve_flows
        from e2e.lib.flow import PersonaNeeds

        flows = resolve_flows(tour=True)
        ids = [f.id for f in flows]
        self.assertEqual(
            ids,
            [
                "signup_homeowner",
                "signup_tradie",
                "signin_session",
                "tradie_profile_setup",
                "tradie_verification",
                "eligibility_gates",
                "homeowner_search",
                "booking_hourly_direct",
                "booking_urgent_direct",
                "booking_hourly",
                "booking_hourly_reoffer",
                "booking_hourly_no_match_hold",
                "chat",
                "change_schedule",
                "booking_extra_cost",
                "booking_project",
                "booking_project_complete",
                "booking_project_board",
                "booking_price_change",
                "payment_receipt_resubmit",
                "booking_cancel",
                "booking_dispute",
                "booking_review",
                "tradie_daily",
                "notifications",
                "safety_blocks_reports",
                "profile_settings",
                "admin_users_flags",
                "admin_payouts_refunds",
                "admin_staff_invite",
                "admin_ops",
                "direct_payment_happy",
                "direct_payment_part_and_reject",
                "direct_payment_waived",
                "direct_mode_stamping",
                "admin_direct_ops",
                "credential_confirm",
                "credential_reject",
                "warning_dispute",
            ],
        )

        merged = PersonaNeeds.merge(f.personas for f in flows)
        self.assertEqual(merged.homeowners, 1)
        self.assertEqual(merged.tradies, 3)
        self.assertEqual(merged.staff, 2)

        actors = tuple(dict.fromkeys(a for f in flows for a in f.actors))
        self.assertEqual(actors, ("homeowner", "tradie", "admin"))

    def test_u4_7_no_show_is_opt_in_and_dispute_refund_is_retired(self):
        from e2e.flows import discover_flows, get_flow

        no_show = get_flow("booking_no_show")
        self.assertIsNone(no_show.parked)
        self.assertIn("R4", no_show.opt_in or "")
        self.assertNotIn("booking_dispute_refund", discover_flows())


class NotificationsFlowTests(unittest.TestCase):
    def _ctx(self, mod):
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        return FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/m.json"),
            manifest={
                "serviceId": 1,
                "personas": [
                    {"role": "homeowner", "email": "ho@fixo.test", "password": "x"},
                    {"role": "tradie", "email": "tr@fixo.test", "password": "x"},
                    {"role": "staff", "email": "st@fixo.test", "password": "x"},
                ],
            },
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("homeowner", 0): "ho", ("tradie", 0): "tr", ("staff", 0): "st"},
        )

    def test_descriptor_contract(self):
        from e2e.flows import notifications as mod

        self.assertEqual(mod.FLOW.actors, ("homeowner", "tradie", "admin"))
        self.assertEqual(mod.FLOW.personas, PersonaNeeds(1, 1, 1))
        self.assertIn("notifications", flow_registry.TOUR_ORDER)

    def test_pre_roll_builds_real_state_and_post_asserts_check_bell_and_mail(self):
        from e2e.flows import notifications as mod

        ctx = self._ctx(mod)
        rows = [{"id": 1, "entityType": "credential", "readUtc": None}]

        def fake_get(path, token=None):
            if path.startswith("/profile"):
                return {"id": "tradie-1"}
            if path.startswith("/admin/notifications"):
                return {"items": rows, "unreadCount": 1}
            return {}

        posts = []

        def fake_post(path, token=None, body=None):
            posts.append(path)
            if path == "/jobs":
                return {"id": 100 + len(posts)}
            if path.endswith("/quotes"):
                return {"id": 7}
            return {}

        with mock.patch.object(mod, "get", side_effect=fake_get), \
             mock.patch.object(mod, "post", side_effect=fake_post), \
             mock.patch.object(mod, "upload_credential", return_value=55) as m_up:
            data = mod._pre_roll(ctx)

        m_up.assert_called_once()
        self.assertEqual(data["cred_id"], "55")
        self.assertTrue(data["quote_job"].isdigit() and data["hold_job"].isdigit())
        self.assertNotEqual(data["quote_job"], data["hold_job"])
        self.assertIn("/jobs/%s/request" % data["quote_job"], posts)

        ctx.data.update(data)
        rows[0]["readUtc"] = "2026-12-03T00:00:00Z"
        with mock.patch.object(mod, "_has_homeowner_no_tradie_email", return_value=True), \
             mock.patch.object(mod, "_mailhog_staff_alert_count", return_value=1), \
             mock.patch.object(mod, "get", side_effect=fake_get), \
             mock.patch.object(mod, "delete"), \
             mock.patch.object(mod, "status_of", return_value="Cancelled"):
            mod._post_asserts(ctx)

        rows[0]["readUtc"] = None
        with mock.patch.object(mod, "_has_homeowner_no_tradie_email", return_value=True), \
             mock.patch.object(mod, "_mailhog_staff_alert_count", return_value=1), \
             mock.patch.object(mod, "get", side_effect=fake_get):
            with self.assertRaises(Exception):
                mod._post_asserts(ctx)


class _FakeSafetyApi:
    """Stateful stand-in for the API calls the safety flow makes."""

    REPORT_NOTE = "Reported by user ho-1: E2E report from the safety flow"

    def __init__(self, old_flags=None):
        from e2e.lib.api import StepFailed

        self.StepFailed = StepFailed
        self.blocked = False
        self.next_id = 100
        self.board_job = None
        self.flags = list(old_flags or [])
        self.refusal = "POST /jobs/1/request -> HTTP 400: tradie_unreachable: not available for this service"

    def _open_flag(self):
        return next((f for f in self.flags if f["type"] == "Abuse" and not f["resolved"]), None)

    def report(self, note):
        flag = self._open_flag()
        if flag is None:
            flag = {"id": 50 + len(self.flags), "type": "Abuse", "counter": 0, "thresholdHit": False,
                    "resolved": False, "note": ""}
            self.flags.append(flag)
        flag["counter"] += 1
        flag["thresholdHit"] = flag["counter"] >= 3
        flag["note"] = (flag["note"] + "\n" + note).strip()

    def get(self, path, token=None):
        if path == "/profile":
            return {"id": "tradie-1" if token == "tr" else "ho-1"}
        if path.endswith("/tradies"):
            return [] if self.blocked else [{"tradieId": "tradie-1"}]
        if path.startswith("/tradie/available-jobs"):
            return {"items": [] if self.blocked else [{"id": self.board_job}]}
        if path == "/profile/blocks":
            return [{"blockedUserId": "tradie-1"}] if self.blocked else []
        if path == "/admin/users/tradie-1":
            return {"flags": self.flags}
        return {}

    def post(self, path, token=None, body=None):
        if path == "/jobs":
            self.next_id += 1
            if (body or {}).get("jobType") == "Project":
                self.board_job = self.next_id
            return {"id": self.next_id}
        if path == "/profile/report":
            self.report("Reported by user ho-1: %s" % body["reason"])
            return None
        if path.endswith("/flags/resolve"):
            for f in self.flags:
                f["resolved"] = True
            return None
        if path.endswith("/request"):
            if self.blocked:
                raise self.StepFailed(self.refusal)
            return {"id": 1}
        return {}

    def delete(self, path, token=None):
        if path.startswith("/profile/block/"):
            if not self.blocked:
                raise self.StepFailed("DELETE -> HTTP 404")
            self.blocked = False
        return None

    def patch(self, mod):
        def fake_poll(desc, fn, timeout=None):
            if not fn():
                raise self.StepFailed("poll failed: %s" % desc)

        return [
            mock.patch.object(mod, "get", side_effect=self.get),
            mock.patch.object(mod, "post", side_effect=self.post),
            mock.patch.object(mod, "delete", side_effect=self.delete),
            mock.patch.object(mod, "poll", side_effect=fake_poll),
            mock.patch.object(mod, "status_of", return_value="Cancelled"),
        ]


class SafetyFlowTests(unittest.TestCase):
    def _ctx(self, mod):
        from e2e.lib.flow import FlowContext
        from e2e.lib.stage import Show

        return FlowContext(
            flow=mod.FLOW,
            manifest_path=Path("/tmp/m.json"),
            manifest={
                "serviceId": 1,
                "personas": [
                    {"role": "homeowner", "email": "ho@fixo.test", "password": "x"},
                    {"role": "tradie", "email": "tr@fixo.test", "password": "x"},
                    {"role": "staff", "email": "st@fixo.test", "password": "x"},
                ],
            },
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
            _tokens={("homeowner", 0): "ho", ("tradie", 0): "tr", ("staff", 0): "st"},
        )

    def _run(self, api, fn, mod, *args):
        patches = api.patch(mod)
        for p in patches:
            p.start()
        try:
            return fn(*args)
        finally:
            for p in patches:
                p.stop()

    def _simulate_ui(self, api):
        """What the homeowner and staff do on screen between pre-roll and post-asserts."""
        api.report(api.REPORT_NOTE)
        api.blocked = True
        for f in api.flags:
            if not f["resolved"]:
                f["resolved"] = True

    def test_descriptor_contract(self):
        from e2e.flows import safety_blocks_reports as mod

        self.assertEqual(mod.FLOW.actors, ("homeowner", "tradie", "admin"))
        self.assertEqual(mod.FLOW.personas, PersonaNeeds(1, 1, 1))
        self.assertIn("safety_blocks_reports", flow_registry.TOUR_ORDER)

    def test_pre_roll_primes_two_reports_and_ignores_old_resolved_flags(self):
        from e2e.flows import safety_blocks_reports as mod

        old = [{"id": 7, "type": "Abuse", "counter": 3, "thresholdHit": True, "resolved": True, "note": "old"}]
        api = _FakeSafetyApi(old_flags=old)
        data = self._run(api, mod._pre_roll, mod, self._ctx(mod))

        self.assertEqual(data["tradie_id"], "tradie-1")
        self.assertEqual(data["known_flag_ids"], "7")
        self.assertNotEqual(data["list_job"], data["board_job"])
        new = [f for f in api.flags if f["id"] != 7]
        self.assertEqual(len(new), 1)
        self.assertEqual(new[0]["counter"], 2)
        self.assertFalse(new[0]["thresholdHit"])

    def test_pre_roll_fails_if_tradie_not_listed_before_block(self):
        from e2e.flows import safety_blocks_reports as mod

        api = _FakeSafetyApi()
        api.blocked = True  # a leftover block that cannot be cleared
        api.delete = lambda path, token=None: None
        with self.assertRaises(Exception):
            self._run(api, mod._pre_roll, mod, self._ctx(mod))

    def test_post_asserts_pass_and_restore_the_fabric(self):
        from e2e.flows import safety_blocks_reports as mod

        api = _FakeSafetyApi()
        ctx = self._ctx(mod)
        ctx.data.update(self._run(api, mod._pre_roll, mod, ctx))
        self._simulate_ui(api)
        self._run(api, mod._post_asserts, mod, ctx)
        self.assertFalse(api.blocked, "post-asserts must unblock so later flows are unaffected")

    def test_post_asserts_fail_when_refusal_discloses_the_block(self):
        from e2e.flows import safety_blocks_reports as mod

        api = _FakeSafetyApi()
        api.refusal = "POST /jobs/1/request -> HTTP 400: tradie_unreachable: you blocked this user"
        ctx = self._ctx(mod)
        ctx.data.update(self._run(api, mod._pre_roll, mod, ctx))
        self._simulate_ui(api)
        with self.assertRaises(Exception) as caught:
            self._run(api, mod._post_asserts, mod, ctx)
        self.assertIn("discloses", str(caught.exception))
        self.assertFalse(api.blocked, "cleanup must run even when an assertion fails")

    def test_post_asserts_fail_when_flag_not_resolved_by_staff(self):
        from e2e.flows import safety_blocks_reports as mod

        api = _FakeSafetyApi()
        ctx = self._ctx(mod)
        ctx.data.update(self._run(api, mod._pre_roll, mod, ctx))
        api.report(api.REPORT_NOTE)
        api.blocked = True  # staff never resolved the flag
        with self.assertRaises(Exception) as caught:
            self._run(api, mod._post_asserts, mod, ctx)
        self.assertIn("resolved", str(caught.exception))


class PaymentModeContractTests(unittest.TestCase):
    """E2.2: every registered money flow must declare payment_mode and restore in cleanup."""

    MONEY_MARKERS = (
        "/payment",
        "/admin/payments",
        "/direct-payment",
        "/direct-receipts",
        "/tradie/fees",
        "/admin/fee-statements",
        "/admin/fee-ledger",
        "upload_receipt",
        "submit_direct_receipt",
        "submit_fee_receipt",
    )

    def test_every_money_flow_declares_mode_and_cleanup(self):
        import importlib
        import inspect
        from e2e import flows as flow_registry

        for flow in flow_registry.list_flows():
            mod = importlib.import_module(f"e2e.flows.{flow.id}")
            src = inspect.getsource(mod)
            if any(marker in src for marker in self.MONEY_MARKERS):
                self.assertIn(
                    flow.payment_mode,
                    ("Platform", "Direct"),
                    f"flow {flow.id!r} touches payment/fee routes but does not declare payment_mode",
                )
                self.assertIsNotNone(
                    flow.cleanup,
                    f"flow {flow.id!r} declares payment_mode={flow.payment_mode!r} but has no cleanup hook",
                )
                self.assertTrue(
                    any(
                        fn in src
                        for fn in (
                            "pin_platform",
                            "pin_mode",
                            "payment_mode(",
                            "create_direct_job_to_awaiting_confirmation",
                        )
                    ),
                    f"flow {flow.id!r} does not pin its payment mode in pre_roll",
                )
