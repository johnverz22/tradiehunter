"""Stack-free tests for Direct payment helpers, settings, and flows (plan 15 E7.1)."""
from __future__ import annotations

import json
import unittest
from decimal import Decimal
from pathlib import Path
from unittest import mock

from e2e import flows as flow_registry
from e2e.lib import api, settings
from e2e.lib.flow import FlowContext
from e2e.lib.stage import Show


class DirectApiHelperTests(unittest.TestCase):
    def test_direct_and_fee_helpers_hit_expected_routes(self):
        calls: list[tuple[str, str, object]] = []

        def fake_request(method, path, token=None, body=None, raw=None, content_type=None):
            calls.append((method, path, body if body is not None else content_type))
            return {"ok": True}

        with mock.patch.object(api, "_request", side_effect=fake_request):
            api.direct_summary(42, "ho-tok")
            api.submit_direct_receipt(42, Decimal("120.50"), "ho-tok")
            api.confirm_direct_receipt(42, 7, "tr-tok")
            api.reject_direct_receipt(42, 7, "wrong amount", "tr-tok")
            api.escalate_direct(42, "ho-tok", note="paid twice")
            api.tradie_fees("tr-tok")
            api.fee_statement(9, "tr-tok")
            api.submit_fee_receipt(9, Decimal("50.00"), "tr-tok")
            api.admin_fee_statements("st-tok", status="Issued", take=25)
            api.admin_fee_statement(9, "st-tok")
            api.admin_fee_ledger("st-tok", tradieId="tr-1", waived=False)
            api.verify_fee_receipt(9, 3, Decimal("50.00"), "st-tok")
            api.reject_fee_receipt(9, 3, "blurry", "st-tok")

        paths = [(m, p) for m, p, _ in calls]
        self.assertEqual(
            paths,
            [
                ("GET", "/jobs/42/direct-payment"),
                ("POST", "/jobs/42/direct-receipts"),
                ("POST", "/jobs/42/direct-receipts/7/confirm"),
                ("POST", "/jobs/42/direct-receipts/7/reject"),
                ("POST", "/jobs/42/direct-payment/escalate"),
                ("GET", "/tradie/fees"),
                ("GET", "/tradie/fees/statements/9"),
                ("POST", "/tradie/fees/statements/9/receipts"),
                ("GET", "/admin/fee-statements?take=25&status=Issued"),
                ("GET", "/admin/fee-statements/9"),
                ("GET", "/admin/fee-ledger?tradieId=tr-1&waived=False"),
                ("POST", "/admin/fee-statements/9/receipts/3/verify"),
                ("POST", "/admin/fee-statements/9/receipts/3/reject"),
            ],
        )


class PaymentSettingsTests(unittest.TestCase):
    BASE = {
        "mode": "Platform",
        "homeownerPercent": Decimal("10"),
        "tradiePercent": Decimal("15"),
        "trialActive": False,
        "periodDay": "Monday",
        "dueDays": 3,
        "autoConfirmHours": 72,
        "accountName": "TradieHunter Fees Ltd",
        "accountNumber": "01-0101-0101010-00",
        "referenceFormat": "TH-FEE-{statementId}",
    }

    def test_payment_mode_restores_on_exception(self):
        state = dict(self.BASE)
        puts: list[dict] = []

        def fake_get(path, token=None):
            return dict(state)

        def fake_put(path, token=None, body=None):
            puts.append(dict(body))
            state.update(body)
            return dict(state)

        with mock.patch.object(api, "superadmin_token", return_value="sa-tok"), \
             mock.patch.object(api, "get", side_effect=fake_get), \
             mock.patch.object(api, "put", side_effect=fake_put):
            with self.assertRaises(RuntimeError):
                with settings.payment_mode("Direct", trialActive=True):
                    self.assertEqual(state["mode"], "Direct")
                    self.assertTrue(state["trialActive"])
                    raise RuntimeError("boom")

        self.assertEqual(state["mode"], "Platform")
        self.assertFalse(state["trialActive"])
        self.assertEqual(len(puts), 2)

    def test_pin_and_restore_mode_is_idempotent(self):
        state = dict(self.BASE)
        puts: list[dict] = []

        def fake_get(path, token=None):
            return dict(state)

        def fake_put(path, token=None, body=None):
            puts.append(dict(body))
            state.update(body)
            return dict(state)

        flow_registry.discover_flows()
        ctx = FlowContext(
            flow=flow_registry.get_flow("direct_payment_happy"),
            manifest_path=Path("/tmp/m.json"),
            manifest={},
            run_dir=Path("/tmp"),
            show=Show(False),
            ctl="http://127.0.0.1:5099",
        )

        with mock.patch.object(api, "superadmin_token", return_value="sa-tok"), \
             mock.patch.object(api, "get", side_effect=fake_get), \
             mock.patch.object(api, "put", side_effect=fake_put):
            settings.pin_mode(ctx, "Direct", trialActive=True)
            self.assertEqual(state["mode"], "Direct")
            settings.restore_mode(ctx)
            self.assertEqual(state["mode"], "Platform")
            # Second restore is a no-op.
            settings.restore_mode(ctx)
            self.assertEqual(len(puts), 2)


class DirectFlowDescriptorTests(unittest.TestCase):
    def test_direct_flows_registered_and_opt_ins_marked(self):
        flow_registry.discover_flows()
        expected = (
            "direct_payment_happy",
            "direct_payment_part_and_reject",
            "direct_payment_waived",
            "direct_payment_auto_confirm",
            "direct_fee_statement",
            "direct_fee_freeze",
            "direct_mode_stamping",
            "admin_direct_ops",
        )
        for fid in expected:
            f = flow_registry.get_flow(fid)
            self.assertEqual(f.payment_mode, "Direct", fid)
            self.assertIsNotNone(f.cleanup, fid)
            self.assertIn(fid, flow_registry.TOUR_ORDER, fid)

        for opt_id in ("direct_payment_auto_confirm", "direct_fee_statement", "direct_fee_freeze"):
            self.assertTrue(flow_registry.get_flow(opt_id).opt_in, opt_id)
