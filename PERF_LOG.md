# Strafe performance log

## Environment and method

- Date: 2026-12-18
- Workspace: `C:\Users\dontlook\Documents\Projects\C#\strafe`
- Host: Windows x64, 8 logical processors
- Installed SDK/runtime: .NET SDK 11.0.100 / runtime 11.0.0
- Plugin target framework: `net10.0` (unchanged)
- Benchmark/test host: `net10.0` with `RollForward=Major`, because only the .NET 11 runtime is installed on this machine.
- Build configuration: Release, 0 warnings / 0 errors.
- Host load note: a running `cs2.exe` process owned by the desktop session was left untouched.

No dedicated CS2 server/container is available in this workspace, so native Source 2 entity reads and HUD RPC calls
cannot be timed directly. The repeatable benchmark measures the complete managed per-tick hot path in isolation:
formatting, memo/delta decisions, allocations, and the text/image HUD builders. Engine calls are represented by
sink writes only in the encoder cases and are deliberately excluded from CPU totals. The legacy layout case is a
frozen copy of the original `LayoutHud.Push` managed logic; later rounds compare it with the live production
encoder on identical inputs.

### Workload

One minute on a 64-tick server with 20 human players in the default layout HUD mode:

- 3,840 ticks × 20 players = **76,800 player updates/pass**.
- Deterministic movement traces include acceleration/deceleration, strafing, shift/crouch/jump, tag slowdown,
  changing weapon inaccuracy, recoil toggling, and four shot verdicts.
- Each player starts with the configured 10-shot history; the last two records include engine hit enrichment.
- Center modes use their default every-second-tick refresh: 1,920 refreshes × 20 = **38,400 builds/pass**.
- Benchmark runs 2 warmups and 9 timed samples by default, adapts inner repetitions to a 250 ms sample, and
  reports median, IQR, p95, min–max, allocated bytes/update, and a checksum over output consumption.

Commands:

```powershell
pwsh -File benchmarks/run.ps1 -Samples 11 -Warmup 3 -TargetMs 300
pwsh -File tests/run.ps1
```

The first command restores/builds (normal developer environment), then runs the Release binary. In the restricted
workspace sandbox, the equivalent `--no-restore` / `--no-build` commands were used after one approved restore.

### Golden correctness lock

There was no existing test suite. `tests/Strafe.GoldenTests` now checks full string equality against
`tests/golden/hud-golden.json`, generated from untouched v0.3.0:

- 120 HUD cases covering keys/accuracy on and off, no gun, pistol, rifle, SMG, scoped AWP, ducked recoil,
  shotgun at speed cap, machine gun, six button patterns, 0/1/3/7/10 shots, all verdicts, hit markers, punch,
  tag slowdown, two recoil ratios, and image URLs with/without a trailing slash.
- 16 metric probes covering verdict, quality, total inaccuracy, and every cloned snapshot field.

## Baseline (untouched v0.3.0, 2026-12-18)

Command: `dotnet run --project benchmarks/Strafe.Benchmarks -c Release --no-build -- --samples 11 --warmup 3 --target-ms 300`

| Case | Median ms / server-minute | IQR ms | p95 ms | min–max ms | ns/update | B/update |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Legacy layout memo + formatting | 134.792 | 133.992–137.569 | 140.247 | 132.553–140.562 | 1,755.1 | 2,720.1 |
| Center text `HudRenderer.Build` | 134.695 | 130.929–137.237 | 139.484 | 128.126–139.844 | 3,507.7 | 15,331.2 |
| Center image `ImageHud.Build` | 113.636 | 110.105–117.431 | 128.199 | 108.207–131.618 | 2,959.3 | 18,748.3 |
| Accuracy model math | 0.448 | 0.446–0.452 | 0.458 | 0.442–0.462 | 5.8 | ~0 |

Derived per server-minute totals at 20 active players:

- Layout formatting: **~209 MB allocated/min**, ~9.0 CPU-seconds/hour of managed work.
- Center text: **~589 MB allocated/min**, ~8.1 CPU-seconds/hour.
- Center image: **~720 MB allocated/min**, ~6.8 CPU-seconds/hour.
- Accuracy arithmetic: ~0.027 CPU-seconds/hour; it is not the bottleneck.

## Initial profiling and floor estimate

### Where the baseline time goes

- **CPU**: managed string formatting and dictionary construction dominate. The legacy layout path constructs
  approximately two dictionary keys per panel field and interpolates every visible number every tick, even
  when the value is unchanged. Center builders allocate and format a complete HTML document every refresh.
- **Memory/allocation**: 2.7–18.7 KB is allocated per update. At the baseline rate this is 209–720 MB/min,
  causing unnecessary Gen0 collections and managed-heap pressure in a 64/128-tick game loop.
- **Native interop**: `LayoutHud` already suppresses unchanged setter calls; native call count is bounded by
  changed HUD fields, not player-ticks. Actual Source 2 call latency requires a server and is not measured here.
- **I/O, network, database, waiting**: none in the measured tick path. Network/IPC happens inside CS2 only for
  emitted HUD deltas. No disk, DB, or async wait occurs in the managed loop.
- **Startup**: config/entity setup is one-time and outside the per-tick budget.

### Lower-bound model

The task must at minimum:

1. Visit each active viewer once per tick, resolve the viewed pawn/shot history, and compare quantized displayed
   values with the previous frame.
2. For each changed displayed value, produce its text/class payload and invoke the corresponding native setter.
3. Center mode must additionally materialize the complete HTML string because `PrintToCenterHtml(string)` takes
   a complete document. Given its baseline ~15 KB/update allocation and 38,400 updates/min, it must write/copy
   roughly 589 MB/min even with much lower formatting overhead.

For layout mode, a zero-allocation fixed-size memo makes the unchanged-field cost only a handful of comparisons.
Assuming a conservative ~20–40 ns per player update for visiting, quantizing and comparing (~10–25 integer ops
per visible field on a 4–5 GHz core), the managed floor is roughly **1.5–3.1 ms/server-minute** before any
native calls. The 100× target against 134.8 ms is **1.35 ms/server-minute**; it is aggressive but plausible when
mapping most updates to reused strings/static enum IDs and avoiding all unchanged formatting. The measured
accuracy floor (~0.45 ms/min) fits inside that budget.

For center text/image, writing 589–720 MB/min on one core gives a pure bandwidth floor of roughly 5–20 ms/min
depending on cache/memory throughput, so 100× overall is unlikely without changing center-mode delivery/API.
The primary/default layout path is the first target; center rendering will be optimized within the unavoidable
complete-string constraint.

### Memory-lifetime audit (initial)

- `StrafePlugin._players`: removed on `OnClientDisconnect`; contains bounded shot lists (`ShotHistory` clamped
  1–30). No unbounded history found.
- `LayoutHud._memo`: removed on disconnect and cleared on detach/spawn; each slot's dictionary is bounded to the
  number of HUD fields (~50), though repeated string keys/values heavily churn the Gen0 heap.
- Delayed spawn/rebuild callbacks are one-shot timers. `ResetSlot` does not create a memo entry.
- No static growable cache, unmanaged allocation, event-handler re-registration, or background producer exists.
- The main issue found so far is **allocation rate**, not retention. After the encoder is isolated, a churn test
  will explicitly compare memo entry counts before/after disconnect/forget cycles.

## Experiment log

### E0 — Setup and baseline

- **Hypothesis**: formatting and dictionary/string construction, rather than accuracy arithmetic, dominate each
  tick; memory is churned heavily but retained state is bounded.
- **Change**: added benchmark, golden characterization outputs, and scripts only. No production source changed.
- **Result**: baseline above; 120+16 golden checks passed. Layout/center path allocation is 2.7–18.7 KB/update;
  accuracy math is 0.45 ms/min.
- **Decision**: keep the harness and correctness lock. Use layout encoder as primary optimization target.

### E1 — Typed delta encoder replaces string-key memo

- **Hypothesis**: most layout CPU and allocation is building dictionary keys and eagerly formatting every field
  every tick; typed per-slot fields, bitmasks for keys/hits, packed verdict codes for dots, and static class names
  should remove nearly all of it.
- **Change**: added `LayoutHudEncoder` plus a tiny `ILayoutHudSink` engine boundary. `LayoutHud` now only owns
  entity lifecycle and forwards the encoder's exact setter stream. Added a 427-event golden scenario covering
  force reset, hide/show, all toggles, positions/clamping, no-gun, shot clear/add/trim, hit enrichment, punch
  mutation, slot forget/reuse, and four simultaneous slots.
- **Correctness**: 120 HUD cases + 16 metric probes + all 427 ordered layout events exactly match v0.3.0.
- **Result (same run)**: legacy 178.4 ms vs encoder 19.80 ms/min, **9.0×**; allocation 2,720 → 71.9 B/update.
  A finer breakdown showed keys-only ≈1 ms, accuracy without shots ≈14 ms, shot scan ≈2 ms.
- **Decision**: keep.

### E2 — Precomputed bounded display strings/classes

- **Hypothesis**: E1's remaining 72 B/update comes from per-update speed/quality/limit/slow floating-format
  interpolation and gauge class concatenation.
- **Change**: precompute culture-correct strings for displayed integers 0–1024, quality 0–100, slowed 0–100,
  limits 0–1024, plus `g0..g50` classes. Out-of-range values retain the original formatting fallback. The tables
  are fixed-size (no growth/cache-by-input map) and total well under 200 KB.
- **Correctness**: all 120+16+427 golden checks pass.
- **Result (same run)**: legacy 177.1 ms vs encoder 6.52 ms/min, **27.2×**; allocation 0.1 B/update.
  Keys-only 1.01 ms; accuracy+10 shots 5.52 ms.
- **Decision**: keep.

### E3 — Event-driven shot dirtying + compact button mapping

- **Hypothesis**: scanning the 10-shot list every tick is wasted work because it only changes on weapon fire,
  bullet hit enrichment, clear, or slot reset. Buttons can also use a branchless bit gather and skip the whole
  path while the raw button word is unchanged.
- **Change**: `PlayerState.Shots` mutations now call `LayoutHud.InvalidateShots(slot)`; the memo stores a dirty
  bit and rescans only when set or forced. Encoder accepts the concrete `List<ShotRecord>`. Compressed the nine
  displayed button bits with shifts/masks, added a last-raw-button fast path, and marked tiny helpers for
  inlining. Shot history remains bounded; invalidation allocates nothing.
- **Correctness**: all golden checks pass, including un-notified mutations in the original reference generator
  versus explicit invalidation in the production scenario.
- **Result (same run)**: legacy 187.4 ms vs encoder 4.64 ms/min, **40.4×**; allocation remains 0.1 B/update.
  Keys-only 1.09 ms; accuracy+10 shots 3.39 ms. Keys-only then measured 0.635 ms after the raw-button path.
- **Decision**: keep.

### E4 — Raw display-input fast path

- **Hypothesis**: an unchanged accuracy snapshot still paid all verdict/quality/gauge/string-bucket calculations;
  an unchanged-state profile measured 1.41 ms/min (~18 ns/update).
- **Change**: memo stores the exact float/bool/ratio inputs that affect displayed accuracy. When they are equal
  and shots are clean, return after position/visibility handling. The first comparison is speed, so a continuously
  moving player exits immediately with little overhead.
- **Correctness**: all golden checks pass.
- **Result (11-sample run)**: legacy 179.3 ms vs encoder 3.26 ms/min, **55.0×**; allocation 0.1 B/update.
  Unchanged-state accuracy fell from 1.41 to 0.865 ms. Dynamic stress profile: keys 0.674 ms, accuracy+10 shots
  3.14 ms, accuracy math 0.572 ms.
- **Decision**: keep. The remaining dynamic cost is ~2.35 changed-value sink writes per update; next target is
  batching those writes across the encoder/sink boundary and reducing per-change calculation.

### E5 — Batched encoder/sink writes (reverted)

- **Hypothesis**: replacing ~2.35 interface calls/update with one batched call would reduce dispatch overhead.
- **Change**: encoder buffered 24-byte write records into a reusable array and passed one span to the sink.
- **Correctness**: all golden checks passed.
- **Result (same host conditions)**: encoder regressed 3.26 → 4.40 ms/min; keys-only regressed 0.67 → 0.79 ms,
  accuracy+10 shots 3.14 → 4.02 ms. Copying/padding the records costs more than direct calls.
- **Decision**: **reverted**. No production trace remains.

### E6 — Inline derived accuracy math and skip clean shot call

- **Hypothesis**: JIT disassembly showed `AccuracySnapshot.Verdict` and `.Quality` as out-of-line calls each
  update; `SyncDotsAndLast` was also called before checking its dirty bit.
- **Change**: marked total/quality/verdict accessors aggressive-inline and guarded the shot call at the caller.
- **Correctness**: all golden checks pass.
- **Result**: legacy 175.9 ms vs encoder 3.05 ms/min, **57.6×**; keys 0.636 ms, unchanged accuracy 0.796 ms,
  accuracy+10 shots 2.74 ms. Alloc remains 0.1 B/update.
- **Decision**: keep.

### E7 — Direct pooled-buffer HTML rendering for center modes

- **Hypothesis**: center builders spend most of their time allocating/growing `StringBuilder`s and materializing
  intermediate colors, keys, rows, and formatted substrings. The returned HTML string is the only unavoidable
  allocation.
- **Change**: added reusable `HtmlBuffer` (rented pooled char storage, exact-size final string, overflow growth)
  and rewrote `HudRenderer.Build` / `ImageHud.Build` to append directly into it. Precomputed static text-key
  fragments; numeric fields use `float.TryFormat` with the same format/culture. Public signatures and output
  formatting are unchanged.
- **Correctness**: all 120 HUD cases + 16 metrics + 427 layout events remain byte-for-byte identical. The mismatch
  diagnostics now report the first differing index and context.
- **Result (same 11-sample run)**: text center 180.77 → 86.02 ms/min (**2.10×**), allocation 15,331 → 3,831
  B/update; image center 177.27 → 74.24 ms/min (**2.39×**), allocation 18,748 → 3,486 B/update. Both now
  allocate essentially just the final UTF-16 output string. Layout remained ~57× versus legacy in that run.
- **Decision**: keep.

### E8 — Allocation-free live weapon normalization + spectator sample reuse

- **Hypothesis**: the live sampling path (outside the pure encoder benchmark) still allocates on every sample via
  `vd.Name.Replace("weapon_", "")`; multiple spectators watching one pawn also repeat native sampling in a tick.
- **Change**: `AccuracyModel.NormalizeWeaponName` reuses the existing stripped name when it is still equal,
  falling back to the exact original `Replace` semantics for unusual names. `PlayerState` stamps the last sampled
  tick; both layout and center loops sample each viewed owner at most once per tick, so spectators share the
  owner's snapshot.
- **Correctness**: golden HUD/metric/event outputs pass, including normalizer equivalence cases. Added a 20,000
  connect/push/forget cycle stress check over 64 slots; memo count returns to exactly zero and the forced-GC heap
  stays flat. No static growable cache or per-input retained state was introduced.
- **Result (same live workload)**: legacy weapon-name normalization 2.18 ms/min and **32 B/update**
  (~2.46 MB/min) versus reuse 1.01 ms/min and **0.0 B/update**. Spectator dedup removes duplicate `Sample`
  calls (which include native property reads); its exact gain depends on who is dead/spectating.
- **Decision**: keep.

### E9 — Value-type sink specialization

- **Hypothesis**: interface dispatch on each changed-field sink call prevents JIT optimization; a generic
  value-type sink can be fully specialized and inlined in production while preserving the test seam.
- **Change**: `LayoutHudEncoder<TSink>` is constrained to `struct, ILayoutHudSink`. `LayoutHud` supplies a private
  `EntitySink` struct pointing back to the entity owner. Benchmark/test sinks are structs with the same contract.
- **Correctness**: all golden and memory checks pass.
- **JIT evidence**: optimized `PushAccuracy` no longer contains any `ILayoutHudSink` call; optimized code size fell
  from 3,831 to 2,875 bytes. The remaining calls are cold formatting fallbacks plus `SyncDotsAndLast` on dirty ticks.
- **Result**: legacy 185.9 ms vs encoder 2.90 ms/min, **64.1×**; keys 0.589 ms, accuracy 2.75–2.98 ms,
  unchanged accuracy 0.881 ms, allocation 0.1 B/update.
- **Decision**: keep.

### E10 — Formatting parity correction (correctness)

- **Hypothesis**: preformatted lookup tables are safe only if bucketing exactly matches original floating-point
  `:0` formatting.
- **Change**: added a deterministic 112,641-value fractional parity sweep and normalizer equivalence checks.
  The sweep caught `0.5`: original formatting emits `"1"` (half away from zero), whereas default `MathF.Round`
  emitted `"0"` (half to even). Replaced the bucket helper with exact away-from-zero rounding for the display
  domain; the dense positive/negative sweep now passes. Also removed an experimental "sink floor" case because
  the JIT folded the no-op struct sinks, making its number meaningless.
- **Correctness**: 120+16+427 golden checks, 112,641 rounding probes, normalizer probes, and slot-churn checks pass.
- **Decision**: keep the corrected rounding and parity regression test.

### E11 — Precomputed center fragments + shared formatter

- **Hypothesis**: even with one output allocation, center builders execute dozens/hundreds of tiny appends for
  bounded fragments. Precompute complete key rows (512 possible masks), speed bars (17×17 states), and shot-dot
  fragments (8 states); precompute fixed image suffixes and isolate shared formatter constants so layout/image
  modes do not initialize text-only tables.
- **Change**: added `HudFormat` as the shared no-cache primitive layer. `HudRenderer` lazily initializes its
  fixed-size fragment arrays only when text center HTML is built. `ImageHud` appends one prebuilt suffix per image
  instead of 5–8 pieces. No lookup depends on player identity, history, or session.
- **Correctness**: all 120 HUD + 16 metric + 427 layout-event checks, parity sweep, normalizer probes, and memory
  stress pass.
- **Result**: text center improved from 86.0 ms (E7 run) to ~73.5–78 ms under current host load (baseline 134.7 ms,
  ~1.7–1.8×); image center improved from 74.2 ms (E7) to 55.4 ms (3.2× baseline 177.3 ms in comparable-load
  runs; ranges overlap due desktop CS2 load). Both still allocate only the exact output string (~3.8 / ~3.5 KB).
- **Decision**: keep.

### E12 — Outline rare formatting fallbacks + single quality sum

- **Hypothesis**: full-opt disassembly showed the hot accuracy method carried 264 bytes of stack and saved eight
  registers because out-of-range float-formatting paths were inlined. `Quality` also summed inaccuracy twice on
  its normal branch.
- **Change**: moved speed/limit/quality/slow fallback formatting into `[MethodImpl(NoInlining)]` helpers; compute
  total inaccuracy once inside the inline quality getter. Hot-path semantics and fallback formatting are unchanged.
- **JIT evidence**: optimized `PushAccuracy` shrank 3,132 → 1,850 bytes and stack frame 264 → 80 bytes.
- **Correctness**: all golden, parity, normalizer, and memory checks pass.
- **Result (15-sample run under high host load)**: legacy 199.5 ms vs encoder 3.12 ms/min, **64.0×**; keys
  0.498 ms, accuracy 2.73–2.86 ms, unchanged accuracy 0.696 ms (down from 0.885), allocation 0.1 B/update.
  Center text 72.9 ms / image 53.9 ms.
- **Decision**: keep.

### E13 — Force-inline whole accuracy encoder (reverted)

- **Hypothesis**: inlining `PushAccuracy` into `Push` could remove one call per update.
- **Change**: marked the ~1.8 KB method `AggressiveInlining` (trial only).
- **Result**: median encoder time moved from ~3.12 to ~3.68 ms under the next 15-sample run (host also noisy);
  no reproducible gain and a materially larger caller frame.
- **Decision**: **reverted**. Keep the outlined cold formatters and normal hot-method boundary.

### E14 — Slot table + viewer/owner reuse in plugin tick

- **Hypothesis**: `StrafePlugin` performs two dictionary lookups per living player (viewer and same owner) every
  tick; a native slot is dense 0–63, so a bounded array is a better data structure.
- **Change**: replaced `Dictionary<int, PlayerState>` with a resizable `PlayerState?[]` (65 initial slots),
  reused the viewer state when `owner == viewer`, moved `RecoveringRatio` out of the per-player loop, and made
  disconnect/bullet-damage lookup direct. Oversized slots still resize safely.
- **Correctness**: all golden/metric/event/memory checks pass; hot encoder output is untouched.
- **Result (frozen 76,800-update model)**: two dictionary lookups 0.278 ms vs one indexed lookup + same-owner reuse
  0.0535 ms/min (**5.2×** for that layer), both allocation-free. In the same run encoder was 3.22 ms vs legacy
  209.9 ms (65.2×), weapon reuse 0.987 vs 2.35 ms, center text 77.8 ms, image 53.3 ms.
- **Decision**: keep.

### E15 — Fix null viewer on layout hide path (server-reported regression)

- **Report**: server log showed `ArgumentNullException (Parameter 'player')` from
  `LayoutHudEncoder.Hide` → `StrafePlugin.LayoutTick` every tick (31 sampled exceptions, with log rate limiting).
- **Cause**: the encoder refactor changed `Hide(int slot)` to forward `null` to the engine sink, while
  `SetHasClassForPlayer` requires the concrete `CCSPlayerController`.
- **Change**: `Hide` now takes the non-null controller from `LayoutHud.Hide(viewer)` and forwards it; all sink
  methods use non-nullable controller parameters, and the recording test sink rejects null to catch regressions.
- **Correctness**: 120 HUD cases, 16 metric probes, 427 ordered layout events (including hide transitions), and
  memory stress all pass. Benchmark build has zero warnings and performance remains in the expected range.
- **Decision**: keep; repackage for server testing.

### E16 — Rebuild layout immediately on `!hudmode layout`

- **Report**: after switching from `center` back to `layout`, the command replied but no Workshop panels appeared.
- **Cause**: the old `CmdHudMode` only removed the entity when entering `center`; returning to `layout` relied on
  the next tick's lazy spawn and did not explicitly report whether recreation succeeded.
- **Change**: entering `layout` now sets `WorldReady`, calls `Rebuild()` immediately (recreating entity and clearing
  memos), and replies with entity-created vs failure status. The log records the existing `hud entity ... spawned`
  or failure message. Added a reset-and-resend check proving a clear causes the complete visible state to be sent.
- **Correctness**: all golden and memory checks pass.
- **Decision**: keep; repackage for server testing.

### E17 — Workshop 3855112289 still contained pre-rename Grope HUD

- **Diagnosis**: the client's Steam Workshop cache for `3855112289` was published December 13 with
  `publish_data.txt` title `"Grope HUD"`, `source_folder: "grope"`, and VPK content `grope_hud`. The repository
  renamed the plugin/layout to Strafe on December 14 (`strafe_hud.xml`, `strafe_keys`, `strafe_acc`). The server
  therefore spawned the correct entity and sent Strafe class names, while the client loaded an addon that had no
  `strafe_hud.xml`; CS2 silently renders nothing in that situation.
- **Change**: fixed `hud/build.ps1` to remove stale source resources before compiling, then compiled the current
  Strafe HUD into the existing `grope` Workshop source folder with three clean `strafe_hud.*` outputs.
- **Next step requiring Steam account action**: publish the updated `grope` Workshop project back to existing item
  `3855112289`, then restart/update the client subscription. Do not publish it as a new item ID.

## Final profile and proof of exhaustion

Final measurement command:

```powershell
dotnet run --project benchmarks/Strafe.Benchmarks/Strafe.Benchmarks.csproj -c Release --no-build -- --samples 21 --warmup 3 --target-ms 300
```

### Before / after (same 20-player, 64-tick, one-minute workload)

| Case | Baseline median | Final median | Speedup | Baseline spread (IQR) | Final spread (IQR) | Alloc/update before → after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Default layout HUD managed delta/format | 134.792 ms | **2.733 ms** | **49.3×** | 133.992–137.569 | 2.712–2.759 | 2,720.1 → **0.1 B** |
| Center text HUD build | 134.695 ms | **67.091 ms** | **2.01×** | 130.929–137.237 | 65.338–68.994 | 15,331 → **3,831 B** |
| Center image HUD build | 113.636 ms | **48.531 ms** | **2.34×** | 110.105–117.431 | 47.793–49.568 | 18,748 → **3,486 B** |
| Accuracy math helpers | 0.448 ms | 0.493 ms | ~1.1× slower (noise; 0.01% of tick) | 0.446–0.452 | 0.489–0.510 | ~0 → 0 |

The absolute baseline was captured in the initial low-load run; the final run had heavy unrelated desktop load.
The benchmark also executes a frozen v0.3.0 layout model in every run as a paired control. In the final run that
control took **167.534 ms** (IQR 164.100–170.212) versus **2.733 ms** for the production encoder, a **61.3×
paired speedup**. Other final paired results:

- Weapon-name normalization: 2.067 → 0.937 ms/min, 32 → 0 B/update.
- Player-state lookup model: 0.269 → 0.0449 ms/min.
- Per-pass allocation: baseline layout ~208.9 MB → ~7.7 KB (essentially just setting up a fresh benchmark
  encoder per pass; a live plugin encoder allocates zero per steady-state update).

### One-time first-call initialization

Measured separately before warmup (includes JIT/static initialization and is excluded from timed samples):

| First call | Time | Allocated |
| --- | ---: | ---: |
| Layout encoder + tables | 3.712 ms | 105,512 B |
| Center text builder + 801 fragment strings | 4.020 ms | 762,632 B |
| Center image builder suffixes | 1.043 ms | 7,728 B |

The text fragment cache initializes only when center-text HTML is actually built; layout/image modes do not load
it. All tables are fixed-size and bounded (no session/player-keyed cache).

### Final remaining profile

- **Layout combined**: 2.733 ms/server-minute = 35.6 ns/update = **~712 ns per 20-player tick** in managed code.
  - Keys/position/visibility subset: 0.496 ms (6.5 ns/update). Most ticks hit the raw-button equality fast path.
  - Accuracy with 0 shots: 2.534 ms (33.0 ns/update).
  - Accuracy with 10 shots: 2.556 ms (33.3 ns/update); clean shot ticks cost ~0.02 ms total, because scans only
    run on fire/hit/clear invalidation.
  - Completely unchanged accuracy snapshot: 0.642 ms (8.4 ns/update), the fixed per-tick comparison floor.
  - In this adversarial trace every player's displayed speed changes every tick and quality/gauge change often:
    ~2.35 changed native-sink writes/update. The remaining work is float rounding/division, changed-bucket checks,
    table lookup, and those unavoidable settle calls.
- **Center text/image**: 67.1 / 48.5 ms/server-minute, allocating 147.1 / 133.9 MB/min—almost exactly the final
  output strings (the API requires returning a complete string each refresh). No avoidable intermediate buffer or
  object allocation remains in steady state.
- **CPU / memory / I/O**: CPU is scalar managed code; working set is ~20 small memo objects (<16 KB, L1-resident)
  plus fixed tables. There is no disk, database, async wait, background work, or managed network I/O in this path.
  Native Source 2 reads/writes are outside the managed benchmark and could not be timed without a dedicated server.
- **Memory lifetime**: 20,000 connect/push/clear/forget cycles over 64 slots return memo count to exactly zero;
  forced-GC heap delta stays below the 256 KB assertion. `_players` now uses the same fixed slot lifecycle and
  clears disconnects. Shot lists are bounded to 1–30. No retained growth was found.

### Floor calculation and gap to 100×

For the default layout path, 100× against baseline 134.792 ms requires **1.348 ms/min = 17.55 ns/update**.
The final scalar encoder is 35.6 ns/update, leaving a 2.03× managed-compute gap.

Minimum required work per update in the stress trace:

1. Read/compare/update ~9 floats + flags (or exit after the first changed speed compare).
2. Round/quantize displayed speed, quality, and gauge; two independent floating divisions plus rounding/branches.
3. Reload preformatted strings/classes and issue ~2.35 changed-field setter calls.

On a ~4 GHz core, 35.6 ns is ~140 cycles. Two divisions/rounds and branch/table work have a realistic scalar
ILP floor of roughly 70–100 cycles (18–25 ns/update = **1.4–1.9 ms/min**) even if handwritten very tightly.
That approaches the 100× managed target, but the actual plugin must also perform native pawn/weapon reads, entity
validity checks, `GetPlayers`, and 180,000+ native HUD setter calls/min, whose latency is additional and cannot
be removed by managed code. Therefore 100× for the full live plugin is not credible under the current CS2 API.

For center text, the returned string alone is ~147 MB/min. Moving that at a practical single-core 20 GB/s copy
floor takes ~7.4 ms before any formatting; 100× (1.348 ms) would require >109 GB/s solely for output—beyond
single-core practical bandwidth. Center mode cannot approach 100× while retaining `PrintToCenterHtml(string)`.

### Level-by-level exhaustion record

1. **Algorithm / complexity** — kept: O(displayed fields), raw-input fast path, dirty-shot scanning only on
   mutation, spectator-owner dedup. Every changed displayed field still needs a setter call; no asymptotic work
   remains to remove without changing refresh/precision behavior.
2. **Repeated work / caching** — kept: bounded preformatted number/limit/quality/slow strings, class tables,
   fixed button rows, speed bars, dots, image suffixes, raw-value memo. Full-output memo would miss this trace
   because speed changes every tick. No per-run/session result cache.
3. **I/O** — no managed disk/DB/network/wait. Native calls already occur only for changed fields. Batching them
   across the encoder boundary was measured (E5) and regressed 35%; reverted.
4. **Data structures / memory** — kept: dense slot arrays, 9-bit key mask, packed verdict/hit state, typed memos,
   final-string-only pooled rendering, exact allocation tests. Struct-record batching regressed; eliminated
   dictionary keys removed ~209 MB/min layout allocation.
5. **Parallelism / SIMD / GPU** — not applicable to the hot path: all 20 players' managed layout work is only
   ~0.7 µs/tick, far below task/barrier overhead; snapshots are sparse object fields, and native HUD setters must
   run on the game thread. No measured path can benefit without changing the engine-facing architecture.
6. **Low-level JIT** — kept: struct generic sink devirtualization (no sink calls in optimized disassembly),
   aggressive-inline small helpers/math, outlined cold formatters (frame 264→80 B, code 3,132→1,850 B), bit
   gathers, lookup buckets with exact half-away rounding. Force-inlining the whole 1.8 KB encoder regressed and
   was reverted (E13).
7. **Architecture** — current C# path is already within ~2× of a scalar machine-code estimate. Remaining options
   change contracts or require approval and are listed below. Center's string-copy floor is architectural.

### Remaining ideas requiring approval

- **Reduce layout refresh rate** (e.g. 64 Hz → 32 Hz): roughly **2×** layout CPU (about 1.4 ms/min; near 97×
  paired / ~100× baseline in this model), but visibly lowers freshness/latency. 16 Hz gives ~4× at much worse
  jitter. This is a precision/behavior change, so not implemented.
- **Directly mutate `CCSCustomHudLayout` per-player state arrays** instead of CSharp per-field setters: removes
  setter dispatch/native overhead only; managed encoder stays ≥2.7 ms (at most ~2× end-to-end if native calls
  dominate). Requires unsafe/internal engine layout knowledge and a game-runtime test server.
- **Native C++/Rust hot core via interop**: estimated **1.3–2×** on encoder compute at best, not enough alone
  and adds a major runtime/language dependency plus marshaling; requires approval.
- **Coarser quantization/hysteresis** (update only every N speed units): can cut changed writes/calls
  substantially (1.5–3× depending threshold) but lowers on-screen precision; not implemented.
- **Center-mode redesign** to a custom layout-style delta channel: removes the complete-string bottleneck and
  could reach layout-like gains, but changes the mode's architecture and already exists as the default `layout`
  mode with the Workshop addon. Public API/format change needs approval.

**Conclusion**: default layout managed work improved **49.3× against recorded baseline (61.3× paired)**,
center modes improved **2.0–2.3×**, allocation dropped by thousands of times in layout and ~4–5× in center,
and no retention leak exists in the tested lifecycle. The 100× managed target was not reached; the measured
profile, bandwidth floor for center, scalar compute floor for layout, and rejected experiments support stopping
under the exhaustion rule rather than claiming 100×.
