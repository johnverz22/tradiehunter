"""Flow descriptor and runtime context for unified E2E flows (plan 12 U2.1)."""
from __future__ import annotations

from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Callable, Iterable, Optional

from . import api
from .stage import Show

VALID_ACTORS = ("homeowner", "tradie", "admin")


@dataclass(frozen=True)
class PersonaNeeds:
    """Minimum persona-fabric counts required by a flow."""

    homeowners: int = 1
    tradies: int = 1
    staff: int = 1

    def __post_init__(self) -> None:
        if self.homeowners < 0 or self.tradies < 0 or self.staff < 0:
            raise ValueError("persona counts must be >= 0")

    def required_roles(self) -> tuple[str, ...]:
        roles: list[str] = []
        if self.homeowners > 0:
            roles.append("homeowner")
        if self.tradies > 0:
            roles.append("tradie")
        if self.staff > 0:
            roles.append("staff")
        return tuple(roles)

    def as_counts(self) -> dict[str, int]:
        return {"homeowner": self.homeowners, "tradie": self.tradies, "staff": self.staff}

    @classmethod
    def merge(cls, items: Iterable[PersonaNeeds]) -> PersonaNeeds:
        items_list = list(items)
        if not items_list:
            return cls(0, 0, 0)
        return cls(
            homeowners=max(i.homeowners for i in items_list),
            tradies=max(i.tradies for i in items_list),
            staff=max(i.staff for i in items_list),
        )


@dataclass
class FlowContext:
    """Runtime state passed to a flow's pre_roll and post_asserts hooks."""

    flow: Flow
    manifest_path: Path
    manifest: dict[str, Any]
    run_dir: Path
    show: Show
    ctl: str
    data: dict[str, str] = field(default_factory=dict)
    _tokens: dict[tuple[str, int], str] = field(default_factory=dict, repr=False)

    def personas(self, role: str) -> list[dict[str, Any]]:
        return [p for p in self.manifest.get("personas", []) if p.get("role") == role]

    def persona(self, role: str, index: int = 0) -> dict[str, Any]:
        matches = self.personas(role)
        if index >= len(matches):
            raise RuntimeError(
                f"flow '{self.flow.id}' needs {role}[{index}], "
                f"but manifest only has {len(matches)} {role}(s)"
            )
        return matches[index]

    def token(self, role: str, index: int = 0) -> str:
        key = (role, index)
        if key not in self._tokens:
            p = self.persona(role, index)
            self._tokens[key] = api.login((p["email"], p["password"]))
        return self._tokens[key]


PreRollFn = Callable[[FlowContext], Optional[dict]]
PostAssertsFn = Callable[[FlowContext], None]
CleanupFn = Callable[[FlowContext], None]


@dataclass(frozen=True)
class Flow:
    """Descriptor for one independently recordable E2E flow."""

    id: str
    title: str
    actors: tuple[str, ...]
    personas: PersonaNeeds = field(default_factory=PersonaNeeds)
    scenes: tuple[str, ...] = ()
    pre_roll: PreRollFn | None = None
    post_asserts: PostAssertsFn | None = None
    # Runs once at the end of every run, pass or fail (also after a failed scene or a timeout), to put back
    # anything the flow changed globally. Must be idempotent; its own failure is logged, never raised.
    cleanup: CleanupFn | None = None
    dependencies: tuple[str, ...] = ()
    done_signals: tuple[str, ...] | None = None
    job_scenarios: dict[str, str] = field(default_factory=dict)
    timeout_s: int | None = None
    parked: str | None = None
    # Reason this flow is too slow or special for --tour / --all. Still runs when named, or listed in --only.
    opt_in: str | None = None
    # Steps a native-only control forces through the API (photo or file picker, push). Listed in the run report (U8.3).
    native_gaps: tuple[str, ...] = ()
    # The flow types a LINZ address on screen; without LINZ_API_KEY it falls back to the API and the report says so.
    uses_linz: bool = False
    # Payment mode this flow requires ("Platform", "Direct", or None when mode-agnostic).
    payment_mode: str | None = None

    def __post_init__(self) -> None:
        if not self.id or not self.id.replace("_", "").isalnum():
            raise ValueError(f"invalid flow id: {self.id!r}")
        if self.payment_mode not in (None, "Platform", "Direct"):
            raise ValueError(f"flow {self.id!r} has invalid payment_mode: {self.payment_mode!r}")
        if not self.actors:
            raise ValueError(f"flow {self.id!r} must declare at least one actor")
        invalid = [a for a in self.actors if a not in VALID_ACTORS]
        if invalid:
            raise ValueError(f"flow {self.id!r} has unknown actor(s): {invalid}")
        if len(set(self.actors)) != len(self.actors):
            raise ValueError(f"flow {self.id!r} has duplicate actors: {self.actors}")

    @property
    def mobile_actors(self) -> tuple[str, ...]:
        return tuple(a for a in self.actors if a in ("homeowner", "tradie"))

    @property
    def has_admin(self) -> bool:
        return "admin" in self.actors

    @property
    def expected_done_signals(self) -> tuple[str, ...]:
        if self.done_signals is not None:
            return self.done_signals
        return tuple(f"{a}_done" for a in self.actors)
