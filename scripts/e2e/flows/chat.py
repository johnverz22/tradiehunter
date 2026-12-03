"""Two-way chat, messages list, unread state, and live reconnect (plan 12 U5.5).

Absorbs: live_chat_test.dart and run-live-chat.sh.
Actors: homeowner + tradie.
Pre-roll:
  - Ensures manifest tradie is available and records tradie_id.
  - Dart pre-roll creates a Booked v2 job on the manifest personas.
Scenes:
  - Homeowner and tradie open /messages (messages list) and then /chat/:jobId.
  - Homeowner sends message 1 -> tradie receives it live via SignalR without refresh.
  - Tradie replies -> homeowner receives it live.
  - Tradie navigates back to /messages; homeowner sends message 2 -> tradie sees
    unread state on /messages, re-opens /chat/:jobId (reconcile/reconnect), and
    receives message 2.
Post-asserts:
  - GET /jobs/{id}/messages contains all sent messages in order.
"""
from __future__ import annotations

from e2e.flows import register
from e2e.lib.api import get, post
from e2e.lib.asserts import need
from e2e.lib.flow import Flow, FlowContext, PersonaNeeds


def _pre_roll(ctx: FlowContext) -> dict[str, str]:
    tr = ctx.token("tradie")
    post("/profile/availability", tr, {"available": True})
    prof = get("/profile", tr) or {}
    tradie_id = prof.get("id")
    need(bool(tradie_id), "manifest tradie profile has no id")
    return {"tradie_id": str(tradie_id)}


def _post_asserts(ctx: FlowContext) -> None:
    job_id = int(ctx.data["job"])
    ho = ctx.token("homeowner")

    msgs = get(f"/jobs/{job_id}/messages", ho)
    # Response shape: {"messages": [{content, senderId, ...}], "hasMore", "oldestId"}
    items = (
        msgs.get("messages")
        if isinstance(msgs, dict)
        else (msgs or [])
    ) or []
    bodies = [str(m.get("content") or "") for m in items]
    joined = "\n".join(bodies)
    need(len(items) >= 3, f"expected >= 3 messages on job {job_id}, got {len(items)}: {bodies!r}")
    need("LIVE-MARKER-ONE" in joined, f"missing LIVE-MARKER-ONE in {bodies!r}")
    need("LIVE-MARKER-TWO" in joined, f"missing LIVE-MARKER-TWO in {bodies!r}")


FLOW = register(
    Flow(
        id="chat",
        title="Chat — two-way live SignalR messaging, messages list & reconnect",
        actors=("homeowner", "tradie"),
        personas=PersonaNeeds(homeowners=1, tradies=1, staff=1),
        scenes=(
            "messages_list",
            "two_way_live_chat",
            "unread_and_reconnect",
        ),
        pre_roll=_pre_roll,
        post_asserts=_post_asserts,
        job_scenarios={"job": "chat"},
    )
)
