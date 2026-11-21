# Check-ins

The log of the 12-hourly scheduled check-ins (the `tots-session-checkin` task) and the sessions they start. Each run looks at the TOTS_Multiplayer sessions that are running, asks any whose context is too long to finish its task and stop, waits for them, then starts a triage session (log triage, backlog priorities, a soak test) and, after it, a session that continues the backlog. Those sessions add their own entries here. Newest entry at the top.

## 2026-11-22 00:01 NZST — scheduled check-in

- Sessions found running: 1 — "MP BUG-71 + A-17: looks and name tags" (`local_57f4643a-a978-4fb3-b122-37fca7e315b5`, created 2026-11-21 23:00 NZST). Every other TOTS_Multiplayer session was idle.
- Measure: context window usage, 63% (629k of 1M tokens) — over 60%, too long.
- Told to stop: that session (message queued behind its current turn).
- Waiting: 15 minutes (00:01 to 00:16). The session committed A-17 (`22656f3`) and went idle at 00:04; at 00:16 no TOTS_Multiplayer session was running.
- Mid-run, the "TOTS_Multiplayer monitoring and testing" session said the task's step 4 prompt had changed (backlog sessions no longer send push notifications); the current SKILL.md was re-read and its step 4 prompt is the one handed on.
- Sessions started: none. `mcp__ccd_session__start_session` is not available to this automated run (not among its tools, not found by ToolSearch), so the triage session "TOTS: log triage, backlog priorities, soak test" was **proposed** as a task chip (`task_0141cc6a`, no `local_…` id until started). Its prompt is the triage prompt plus a step 5: when done, start (or propose) "TOTS: continue the backlog" with the current step 4 prompt from the task's SKILL.md. Note: a chip starts in a fresh git worktree, so its commits land on that worktree's branch, not `fix/bugs`.
- What went wrong: the sessions could not be started automatically; nothing runs until the user clicks the chip.
