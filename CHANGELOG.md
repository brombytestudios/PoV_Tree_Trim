# Changelog

## 1.0.3 (2026-12-09)
- Same code as 1.0.2 (only the version number changed). Published as the main package for PoV 7; replaces PoV Tree Trim PoV 7 temporary.
- Path of Valheiman 7.5.1: in our offline binding test everything is on and the patches are accepted. In our players' setup with PoV 7.5.1 since 2026-12-09. The startup line still names 7.2.1 and 7.3.0.

## 1.0.2 (2026-12-07)
- First release on Hexium, as PoV Tree Trim PoV 7 temporary.
- One DLL for Path of Valheiman 7.2.1 and 7.3.0.
- The fingerprint of PoV's methods no longer counts the running numbers the compiler assigns, and now includes the bodies of the lambdas, local functions and iterators a method uses. Under PoV 7.3.0 only such a number had changed in `FillDmgPanel`.
- Class values also bind to `ClassTrees.AddStats` with three parameters (PoV 7.3.0); `ClassTrees.CountedNodes` is part of the fingerprint there.
- The check for "nothing has changed" also reads the raven nest, the raven path and the keystone areas (PoV 7.3.0 only).
- The startup line names the PoV versions the plugin was checked with. The core logic is unchanged from 1.0.1.

## 1.0.1 (2026-12-07, not published)
- For Path of Valheiman 7.2.1 only.
- Class values are computed once per stat computation (`Reuse class values`).
- `Spread limit ms`: a spread stat computation that takes too long is finished within the same frame.
- The kept "before" values also depend on the active class and its chosen nodes.
- Passed the automated run in the game under PoV 7.2.1 (90 passed, 0 failed, 1 left out). It was never shipped on its own.

## 1.0.0 (2026-12-07, not published)
- First build: hover delay, delayed and spread damage preview, reuse of results, stopwatch.
- Failed the automated run in the game and was never shipped. Passing over nodes was fixed, but tooltip and preview took 8.6 s on average to complete: each spread pass ran in a new frame, where PoV's per-frame memory was empty, so every pass paid the full cost again.
