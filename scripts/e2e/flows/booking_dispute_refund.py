"""Post-payment dispute refund flow (plan 12 U4.7 — parked per Appendix C risk R5).

AdminService.ResolveDisputeAsync currently throws InvalidOperationException
('Refund outcomes are not supported yet.') for FullRefund and PartialRefund.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.flow import Flow, PersonaNeeds

FLOW = register(
    Flow(
        id="booking_dispute_refund",
        title="Dispute refund — post-payment dispute resolved with refund",
        actors=("homeowner", "tradie", "admin"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        parked="R5: AdminService.ResolveDisputeAsync rejects FullRefund/PartialRefund ('Refund outcomes are not supported yet.')",
    )
)
