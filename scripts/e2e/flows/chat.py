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
    ho_id = ctx.persona("homeowner")["userId"]
    tr_id = ctx.persona("tradie")["userId"]

    msgs = get(f"/jobs/{job_id}/messages?pageSize=50", ho)
    # Response shape: {"messages": [{id, content, senderId, ...}], "hasMore", "oldestId"}
    items = (
        msgs.get("messages")
        if isinstance(msgs, dict)
        else (msgs or [])
    ) or []
    # History is newest-first; reverse to chronological order.
    chron = list(reversed(items))
    ids = [m.get("id") for m in chron]
    need(len(ids) == len(set(ids)), f"duplicate message ids in {ids!r}")

    expected = [
        (ho_id, "LIVE-MARKER-ONE: tap is under the sink"),
        (tr_id, "TR-REPLY-1: Thanks, on my way!"),
        (ho_id, "HO-MSG-2: gate code is 1234"),
        (tr_id, "TR-REPLY-2: Got it, 10 mins away"),
        (ho_id, "BURST-1: front door is unlocked"),
        (ho_id, "BURST-2: dog is inside"),
        (ho_id, "BURST-3: water main is by the garage"),
        (ho_id, "BURST-4: towels are on the bench"),
        (ho_id, "BURST-5: call if you need anything"),
        (ho_id, "LIVE-MARKER-TWO: spare key with neighbour"),
    ]
    need(len(chron) >= len(expected), f"expected >= {len(expected)} messages on job {job_id}, got {len(chron)}")
    got_pairs = [(m.get("senderId"), str(m.get("content") or "")) for m in chron]
    # Verify exact subsequence order and no duplicate contents.
    need(len(got_pairs) == len(set(got_pairs)), f"duplicate messages found: {got_pairs!r}")
    it = iter(got_pairs)
    for pair in expected:
        need(any(g == pair for g in it), f"missing or out-of-order message {pair!r} in {got_pairs!r}")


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
