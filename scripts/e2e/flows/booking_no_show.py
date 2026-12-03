"""No-show reporting flow (plan 12 U4.7 — parked per Appendix C risk R4).

Mobile UI gates "Report no-show" behind `now > scheduledStartUtc + 15m`
(ho_booked_screen.dart / tr_job_state.dart), and real API routes cannot set a
past scheduledStartUtc or wait 15+ minutes inside a flow.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.flow import Flow, PersonaNeeds

FLOW = register(
    Flow(
        id="booking_no_show",
        title="No-show — homeowner and tradie no-show reporting",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        parked="R4: 15-minute post-scheduled-start gate cannot be reached via real routes without waiting 15+ min",
    )
)
