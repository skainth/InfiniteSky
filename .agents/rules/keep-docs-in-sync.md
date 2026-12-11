---
trigger: always_on
description: Automatically keep InfiniteSky PRD, wireframes, and engineering guardrails in sync with UI/UX, behavior, and platform fixes.
---

# Keep InfiniteSky Spec & Guardrail Docs in Sync

Whenever you implement or refine a feature, UI/UX layout, button label/hierarchy, navigation flow, or platform-specific bug fix in InfiniteSky, automatically update the relevant documentation in `docs/` **as part of the same task and commit** (unless the user explicitly says not to edit docs or not to commit):

1. **`docs/music_organizer_prd.md`** — Update whenever:
   - Functional behavior, default states (e.g., expanded/collapsed sections, default sort, save gating), or post-action navigation changes.
   - Cross-platform button labels, visual hierarchy, responsive sizing rules, or visual polish standards change (Section 9).
   - Tech stack, target frameworks, or supported providers change (Section 8).

2. **`docs/wireframes_and_flows.md`** — Update whenever:
   - Screen flow transitions change (Section 1 Mermaid diagram).
   - Any screen's layout, buttons, badges, pills, or control grouping changes (Screens 1–10).
   - A confirmed UX decision changes (Section 3).

3. **`docs/engineering_guardrails.md`** — Update whenever:
   - You fix a non-obvious platform bug (Windows WinUI 3, Android MediaCodec/AcoustID, MAUI handlers, SQLite, TagLibSharp, or SkiaSharp) that could regress in a future rebuild or regeneration.
   - Record the **exact root cause** and **mandatory fix pattern** concisely so future sessions never repeat the same bug.

## Guidelines
- Keep doc edits concise, concrete, and measurable (exact labels, pixel bounds, states, and library names — avoid vague wording).
- Skip doc updates for pure internal refactors, formatting-only edits, or temporary experiments that do not change user-visible behavior, UX, or platform guardrails.
- Always mention which doc files were updated in your final reply.
