#!/usr/bin/env python3
"""Deprecated shim (plan 12 U7.5): forwards to `scripts/e2e/run.py --tour`.

Kept for one release so old muscle memory and notes still work. Use run.py directly:
    python3 scripts/e2e/run.py --tour          # the whole demo
    python3 scripts/e2e/run.py booking_hourly  # one flow
Old demo-only flags (e.g. --single-flow) are not mapped; run.py will reject them.
"""
import os, sys
run = os.path.join(os.path.dirname(os.path.abspath(__file__)), "e2e", "run.py")
print("e2e-demo.py is deprecated -> running: run.py --tour", *sys.argv[1:], file=sys.stderr)
os.execv(sys.executable, [sys.executable, run, "--tour", *sys.argv[1:]])
