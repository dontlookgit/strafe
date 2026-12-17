using System.Diagnostics;
using System.Globalization;
using System.Text;
using CounterStrikeSharp.API;
using Strafe;

namespace Strafe.Benchmarks;

/// <summary>
/// Dependency-free microbenchmark for the plugin's per-tick managed work.
///
/// Default workload: one minute on a 64-tick server with 20 human players in layout mode.
/// That is 3,840 ticks and 76,800 player HUD updates. Inputs cover changing movement speed, key
/// presses, tag slowdown, ducks, scoped weapons, recoil, shot verdicts, and engine hit enrichment.
/// The center renderer is measured with its default update rate of every second tick: 38,400 builds.
///
/// The legacy-layout case is a frozen copy of the v0.3.0 LayoutHud.Push string/dictionary memo. It lets
/// later runs directly compare an optimised production encoder with the original work on identical inputs.
/// It intentionally excludes game-engine/native calls, which are not available outside a running CS2 server.
/// </summary>
internal static class Program
{
    private const int PlayerCount = 20;
    private const int Ticks = 64 * 60;
    private const int LayoutUpdates = PlayerCount * Ticks;
    private const int CenterUpdates = PlayerCount * (Ticks / 2);

    private static int Main(string[] args)
    {
        int samples = Arg(args, "--samples", 9);
        int warmup = Arg(args, "--warmup", 2);
        double targetMs = Arg(args, "--target-ms", 250);

        Console.WriteLine("Strafe managed hot-path benchmark");
        Console.WriteLine($"Runtime: {Environment.Version}; CPU logical processors: {Environment.ProcessorCount}");
        Console.WriteLine($"Workload: {PlayerCount} players × {Ticks} ticks (64 Hz, 1 minute)");
        Console.WriteLine($"Samples: {samples}; warmup: {warmup}; adaptive target: {targetMs:0} ms/sample");
        Console.WriteLine();

        var inputs = InputFrame.CreateAll();
        var states = CreateStates();
        var shots = CreateShots();
        const string imageBase = "https://hud.example.test/strafe";
        const float recoveringRatio = 0.25f;

        Console.WriteLine("One-time first-call initialization (includes JIT/static tables; excluded from samples):");
        MeasureFirstCall("layout encoder", () =>
        {
            var encoder = new LayoutHudEncoder<CountingLayoutSink>(new CountingLayoutSink());
            encoder.Push(0, null!, PlayerButtons.Forward, states[0], shots, true, true, recoveringRatio, 0, 6, 5);
        });
        MeasureFirstCall("center text", () => HudRenderer.Build(PlayerButtons.Forward, states[0], shots, true, true, recoveringRatio));
        MeasureFirstCall("center image", () => ImageHud.Build(imageBase, PlayerButtons.Forward, states[0], shots, 10, true, true, recoveringRatio));
        Console.WriteLine();

        // Burn through all branch shapes once before collecting timing samples.
        for (int i = 0; i < 2; i++)
        {
            RunLegacyLayout(inputs, states, shots);
            RunCurrentLayout(inputs, states, shots);
            RunTextHud(inputs, states, shots, recoveringRatio);
            RunImageHud(inputs, states, shots, imageBase, recoveringRatio);
            RunAccuracyMath(inputs, states, shots, recoveringRatio);
        }

        var results = new List<Result>
        {
            Measure("legacy-layout (v0.3.0 memo/format)", LayoutUpdates, samples, warmup, targetMs,
                () => RunLegacyLayout(inputs, states, shots)),
            Measure("current-layout encoder", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentLayout(inputs, states, shots)),
            Measure("  profile: keys only", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentLayout(inputs, states, shots, showKeys: true, showAccuracy: false)),
            Measure("  profile: accuracy, 0 shots", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentLayout(inputs, states, [], showKeys: false, showAccuracy: true)),
            Measure("  profile: accuracy, 10 shots", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentLayout(inputs, states, shots, showKeys: false, showAccuracy: true)),
            Measure("  profile: unchanged accuracy", LayoutUpdates, samples, warmup, targetMs,
                () => RunUnchangedCurrentLayout(states, shots)),
            Measure("center-text Build", CenterUpdates, samples, warmup, targetMs,
                () => RunTextHud(inputs, states, shots, recoveringRatio)),
            Measure("center-image Build", CenterUpdates, samples, warmup, targetMs,
                () => RunImageHud(inputs, states, shots, imageBase, recoveringRatio)),
            Measure("accuracy math", LayoutUpdates, samples, warmup, targetMs,
                () => RunAccuracyMath(inputs, states, shots, recoveringRatio)),
            Measure("legacy weapon-name Replace", LayoutUpdates, samples, warmup, targetMs,
                () => RunLegacyWeaponName()),
            Measure("current weapon-name reuse", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentWeaponName()),
            Measure("legacy player-state lookup", LayoutUpdates, samples, warmup, targetMs,
                () => RunLegacyPlayerLookup()),
            Measure("current slot-state lookup", LayoutUpdates, samples, warmup, targetMs,
                () => RunCurrentSlotLookup()),
        };

        Print(results);
        return 0;
    }

    private static Result Measure(string name, int operationsPerPass, int samples, int warmup, double targetMs, Func<long> action)
    {
        // Calibrate inside this process so slow and fast versions receive comparable sample durations.
        int inner = 1;
        var calibration = new Stopwatch();
        while (true)
        {
            calibration.Restart();
            for (int i = 0; i < inner; i++) _ = action();
            calibration.Stop();
            if (calibration.Elapsed.TotalMilliseconds >= 25 || inner >= 4096) break;
            inner = Math.Min(inner * 2, 4096);
        }

        double calibrated = calibration.Elapsed.TotalMilliseconds / inner;
        inner = Math.Clamp((int)Math.Ceiling(targetMs / Math.Max(calibrated, 0.001)), 1, 4096);

        for (int i = 0; i < warmup; i++) _ = action();

        var times = new double[samples];
        var allocated = new long[samples];
        var checksum = new long[samples];
        for (int sample = 0; sample < samples; sample++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long sum = 0;
            for (int i = 0; i < inner; i++) sum += action();
            long end = Stopwatch.GetTimestamp();
            long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

            times[sample] = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds / inner;
            allocated[sample] = (allocatedAfter - allocatedBefore) / inner;
            checksum[sample] = sum;
        }

        if (checksum.Distinct().Count() != 1)
            throw new InvalidOperationException($"{name} produced inconsistent checksums");

        Array.Sort(times);
        Array.Sort(allocated);
        double medianMs = Percentile(times, 0.50);
        double p25Ms = Percentile(times, 0.25);
        double p75Ms = Percentile(times, 0.75);
        double p95Ms = Percentile(times, 0.95);
        long medianAlloc = allocated[allocated.Length / 2];

        return new Result(
            name,
            operationsPerPass,
            inner,
            medianMs,
            p25Ms,
            p75Ms,
            times[0],
            times[^1],
            p95Ms,
            medianAlloc,
            medianMs * 1_000_000 / operationsPerPass,
            medianAlloc / (double)operationsPerPass,
            checksum[0]);
    }

    private static void MeasureFirstCall(string name, Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        action();
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long allocatedEnd = GC.GetAllocatedBytesForCurrentThread();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  {name,-16} {elapsed,8:0.000} ms  {allocatedEnd - before,9:N0} B"));
    }

    private static double Percentile(double[] sorted, double p)
    {
        double rank = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(rank);
        int hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    private static void Print(List<Result> results)
    {
        Console.WriteLine("case                              median ms/pass    IQR ms       p95 ms       min–max ms   ns/update   B/update   inner");
        Console.WriteLine("-------------------------------------------------------------------------------------------------------------------------------------");
        foreach (var r in results)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{r.Name,-33} {r.MedianMs,14:0.0000} {r.P25Ms,7:0.0000}–{r.P75Ms,-7:0.0000} {r.P95Ms,8:0.0000} {r.MinMs,8:0.0000}–{r.MaxMs,-8:0.0000} {r.NsPerUpdate,10:0.0} {r.BytesPerUpdate,10:0.0} {r.Inner,6}"));
        }

        Console.WriteLine();
        Console.WriteLine("Checksums:");
        foreach (var r in results) Console.WriteLine($"  {r.Name}: {r.Checksum}");
    }

    private static int Arg(string[] args, string name, int fallback)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? int.Parse(args[index + 1], CultureInfo.InvariantCulture) : fallback;
    }

    private static double Arg(string[] args, string name, double fallback)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? double.Parse(args[index + 1], CultureInfo.InvariantCulture) : fallback;
    }

    private static AccuracySnapshot[] CreateStates()
    {
        string[] weapons = ["ak47", "m4a1_silencer", "mp9", "deagle", "awp", "nova"];
        var states = new AccuracySnapshot[PlayerCount];
        for (int p = 0; p < states.Length; p++)
        {
            states[p] = new AccuracySnapshot
            {
                Weapon = weapons[p % weapons.Length],
                IsGun = true,
                MaxSpeed = p % 3 == 0 ? 250f : p % 3 == 1 ? 240f : 210f,
                AccurateSpeed = p % 3 == 0 ? 85f : p % 3 == 1 ? 81.6f : 71.4f,
                FullMoveSpeed = p % 3 == 0 ? 237.5f : p % 3 == 1 ? 228f : 199.5f,
                VelocityModifier = 1f,
                OnGround = true,
                Scoped = p % 6 == 4,
                BaseInaccuracy = 0.0045f + p * 0.00037f,
                PenaltyInaccuracy = 0.0012f,
                IncludeRecoil = (p & 1) == 0,
            };
        }
        return states;
    }

    private static List<ShotRecord> CreateShots()
    {
        var records = new List<ShotRecord>(10);
        var verdicts = new[] { ShotVerdict.Accurate, ShotVerdict.Accurate, ShotVerdict.Moving, ShotVerdict.Accurate, ShotVerdict.Recovering };
        for (int i = 0; i < 10; i++)
        {
            var state = new AccuracySnapshot
            {
                Weapon = i % 2 == 0 ? "ak47" : "mp9",
                IsGun = true,
                Speed = 34f + i * 21f,
                MaxSpeed = 250f,
                AccurateSpeed = 85f,
                FullMoveSpeed = 237.5f,
                VelocityModifier = i == 8 ? 0.5f : 1f,
                OnGround = verdicts[i % verdicts.Length] != ShotVerdict.Airborne,
                BaseInaccuracy = 0.0045f,
                PenaltyInaccuracy = i * 0.00022f,
                MoveInaccuracy = i * 0.00031f,
                AirInaccuracy = 0f,
                IncludeRecoil = true,
            };
            records.Add(new ShotRecord
            {
                State = state,
                Verdict = verdicts[i % verdicts.Length],
                Tick = i * 18,
                ShotInSpray = i + 1,
                HasEngineData = i is 5 or 9,
                EngineTotal = 0.006f + i * 0.0002f,
                EngineMove = 0.0014f,
                EngineAir = 0f,
                AimPunchPitch = i == 9 ? 1.2f : 0f,
                AimPunchYaw = i == 9 ? 0.3f : 0f,
                HitVictim = i is 5 or 9 ? "Victim" : null,
            });
        }
        return records;
    }

    private static void ApplyFrame(AccuracySnapshot state, in InputFrame f, int player)
    {
        state.Speed = f.Speed;
        state.VelocityModifier = f.Slow ? 0.52f : 1f;
        state.OnGround = f.OnGround;
        state.Ducked = f.Ducked;
        state.PenaltyInaccuracy = f.InRecoil ? 0.0031f + player * 0.00017f : 0.0002f;
        state.MoveInaccuracy = f.Speed > state.AccurateSpeed ? (f.Speed - state.AccurateSpeed) * 0.000024f : 0f;
        state.AirInaccuracy = f.OnGround ? 0f : 0.021f;
    }

    private static long RunLegacyLayout(InputFrame[] inputs, AccuracySnapshot[] states, List<ShotRecord> shots)
    {
        var memos = new LegacySlotMemo[PlayerCount];
        for (int p = 0; p < memos.Length; p++) memos[p] = new LegacySlotMemo();

        long sink = 0;
        int cursor = 0;
        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int p = 0; p < PlayerCount; p++, cursor++)
            {
                ref readonly var f = ref inputs[cursor];
                ApplyFrame(states[p], in f, p);
                long emitted = LegacyPush(memos[p], states[p], shots, f.Buttons, true, true, 0.25f, p % 16, (p + 6) % 16, (p + 5) % 16);
                sink = unchecked(sink * 31 + emitted + f.ShotRevision);
            }
        }
        return sink;
    }

    private static long RunTextHud(InputFrame[] inputs, AccuracySnapshot[] states, List<ShotRecord> shots, float recoveringRatio)
    {
        long sink = 0;
        int cursor = 0;
        for (int tick = 0; tick < Ticks; tick += 2)
        {
            for (int p = 0; p < PlayerCount; p++, cursor += 2)
            {
                ApplyFrame(states[p], in inputs[cursor], p);
                string html = HudRenderer.Build(inputs[cursor].Buttons, states[p], shots, true, !inputs[cursor].NoAccuracy, recoveringRatio);
                sink = unchecked(sink * 31 + html.Length + html[^1]);
            }
        }
        return sink;
    }

    private static long RunCurrentLayout(InputFrame[] inputs, AccuracySnapshot[] states, List<ShotRecord> shots,
                                         bool showKeys = true, bool showAccuracy = true)
    {
        var sink = new CountingLayoutSink();
        var encoder = new LayoutHudEncoder<CountingLayoutSink>(sink);
        int cursor = 0;
        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int p = 0; p < PlayerCount; p++, cursor++)
            {
                ref readonly var f = ref inputs[cursor];
                ApplyFrame(states[p], in f, p);
                encoder.Push(p, null!, f.Buttons, states[p], shots, showKeys, showAccuracy, 0.25f, p % 16, (p + 6) % 16, (p + 5) % 16);
            }
        }
        return encoder.Sink.Checksum();
    }

    private static long RunUnchangedCurrentLayout(AccuracySnapshot[] states, List<ShotRecord> shots)
    {
        var sink = new CountingLayoutSink();
        var encoder = new LayoutHudEncoder<CountingLayoutSink>(sink);
        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int p = 0; p < PlayerCount; p++)
                encoder.Push(p, null!, 0, states[p], shots, false, true, 0.25f, p % 16, (p + 6) % 16, (p + 5) % 16);
        }
        return encoder.Sink.Checksum();
    }

    private static long RunImageHud(InputFrame[] inputs, AccuracySnapshot[] states, List<ShotRecord> shots, string baseUrl, float recoveringRatio)
    {
        long sink = 0;
        int cursor = 0;
        for (int tick = 0; tick < Ticks; tick += 2)
        {
            for (int p = 0; p < PlayerCount; p++, cursor += 2)
            {
                ApplyFrame(states[p], in inputs[cursor], p);
                string html = ImageHud.Build(baseUrl, inputs[cursor].Buttons, states[p], shots, 10, true, true, recoveringRatio);
                sink = unchecked(sink * 31 + html.Length + html[^1]);
            }
        }
        return sink;
    }

    private static long RunAccuracyMath(InputFrame[] inputs, AccuracySnapshot[] states, List<ShotRecord> shots, float recoveringRatio)
    {
        long sink = 0;
        for (int cursor = 0; cursor < inputs.Length; cursor++)
        {
            int p = cursor % PlayerCount;
            ApplyFrame(states[p], in inputs[cursor], p);
            var s = states[p];
            sink += (int)s.Verdict(recoveringRatio) + (long)(s.Quality * 1000f) + (long)(s.TotalInaccuracy * 1_000_000f);
        }
        // Keep the shot records live so the loop cannot be narrowed to a smaller workload.
        foreach (var shot in shots) sink += (int)shot.Verdict;
        return sink;
    }

    private static long RunLegacyWeaponName()
    {
        const string raw = "weapon_ak47";
        long sink = 0;
        for (int i = 0; i < LayoutUpdates; i++)
        {
            string weapon = raw.Replace("weapon_", "");
            sink += weapon.Length;
        }
        return sink;
    }

    private static long RunCurrentWeaponName()
    {
        const string raw = "weapon_ak47";
        string current = raw[WeaponPrefixLength..];
        long sink = 0;
        for (int i = 0; i < LayoutUpdates; i++)
        {
            current = AccuracyModel.NormalizeWeaponName(raw, current);
            sink += current.Length;
        }
        return sink;
    }

    private const int WeaponPrefixLength = 7;

    private static long RunLegacyPlayerLookup()
    {
        var players = new Dictionary<int, object>();
        for (int p = 0; p < PlayerCount; p++) players[p] = new object();
        long sink = 0;
        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int p = 0; p < PlayerCount; p++)
            {
                players.TryGetValue(p, out var viewer);
                int owner = p;
                players.TryGetValue(owner, out var owned);
                sink += viewer is null ? 0 : 1;
                sink += owned is null ? 0 : 1;
            }
        }
        return sink;
    }

    private static long RunCurrentSlotLookup()
    {
        var players = new object?[65];
        for (int p = 0; p < PlayerCount; p++) players[p] = new object();
        long sink = 0;
        for (int tick = 0; tick < Ticks; tick++)
        {
            for (int vp = 0; vp < PlayerCount; vp++)
            {
                var viewer = players[vp];
                int owner = vp;
                var owned = owner == vp ? viewer : players[owner];
                sink += viewer is null ? 0 : 1;
                sink += owned is null ? 0 : 1;
            }
        }
        return sink;
    }

    // Exact managed logic of Strafe/LayoutHud.cs at v0.3.0, with entity calls represented by the memo write.
    private static long LegacyPush(LegacySlotMemo m, AccuracySnapshot s, List<ShotRecord> shots, PlayerButtons buttons,
                                   bool showKeys, bool showAcc, float recoveringRatio, int keysX, int keysY, int accY)
    {
        long emitted = 0;
        LegacyClass(m, "strafe_keys", "shown", showKeys, ref emitted);
        LegacyClass(m, "strafe_acc", "shown", showAcc, ref emitted);

        if (showKeys)
        {
            LegacyVariant(m, "strafe_keys", "x", LegacyPos(keysX), ref emitted);
            LegacyVariant(m, "strafe_keys", "y", LegacyPos(keysY), ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Forward, "k_w", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Moveleft, "k_a", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Back, "k_s", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Moveright, "k_d", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Speed, "k_shift", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Duck, "k_ctrl", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Jump, "k_space", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Attack, "k_m1", ref emitted);
            LegacyKey(m, buttons, PlayerButtons.Attack2, "k_m2", ref emitted);
        }

        if (showAcc)
        {
            LegacyVariant(m, "strafe_acc", "y", LegacyPos(accY), ref emitted);
            LegacyClass(m, "strafe_acc", "nogun", !s.IsGun, ref emitted);
            var live = s.Verdict(recoveringRatio);
            if (s.IsGun)
            {
                LegacyVariant(m, "pill", "v-", LegacyVerdictKey(live), ref emitted);
                LegacyText(m, "pill_text", LegacyVerdictText(live), ref emitted);
            }
            LegacyText(m, "speed", string.Create(CultureInfo.InvariantCulture, $"{s.Speed:0}"), ref emitted);
            LegacyVariant(m, "speed", "c-", s.Speed > s.AccurateSpeed + 0.5f ? "over" : "ok", ref emitted);
            LegacyText(m, "limit", s.IsGun ? string.Create(CultureInfo.InvariantCulture, $"/ {s.AccurateSpeed:0} u/s") : "u/s", ref emitted);
            LegacyText(m, "quality", s.IsGun ? string.Create(CultureInfo.InvariantCulture, $"{s.Quality * 100f:0}%") : "", ref emitted);
            bool slowed = s.VelocityModifier < 0.995f;
            LegacyClass(m, "slow", "off", !slowed, ref emitted);
            if (slowed) LegacyText(m, "slow", string.Create(CultureInfo.InvariantCulture, $"TAGGED -{(1f - s.VelocityModifier) * 100f:0}%"), ref emitted);

            float max = Math.Max(1f, s.MaxSpeed);
            int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * 50);
            LegacyVariant(m, "gauge", "g", level.ToString(), ref emitted);

            int first = shots.Count - 10;
            for (int i = 0; i < 10; i++)
            {
                int idx = first + i;
                string id = "d" + i;
                if (idx < 0)
                {
                    LegacyVariant(m, id, "s-", null, ref emitted);
                    LegacyClass(m, id, "hit", false, ref emitted);
                }
                else
                {
                    var shot = shots[idx];
                    LegacyVariant(m, id, "s-", LegacyVerdictKey(shot.Verdict), ref emitted);
                    LegacyClass(m, id, "hit", shot.HasEngineData, ref emitted);
                }
            }

            if (shots.Count > 0)
            {
                var last = shots[^1];
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                string t = string.Create(CultureInfo.InvariantCulture, $"LAST  {LegacyVerdictText(last.Verdict)}   {last.State.Speed:0} u/s ({ratio:0.0}×)   bullet #{last.ShotInSpray}");
                if (last.HasEngineData)
                {
                    float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                    t += punch > 0.01f ? string.Create(CultureInfo.InvariantCulture, $"   HIT · punch {punch:0.0}°") : "   HIT";
                }
                LegacyText(m, "last", t, ref emitted);
                LegacyVariant(m, "last", "v-", LegacyVerdictKey(last.Verdict), ref emitted);
            }
            else
            {
                LegacyText(m, "last", "no shots yet", ref emitted);
                LegacyVariant(m, "last", "v-", null, ref emitted);
            }
        }

        m.Force = false;
        return emitted;
    }

    private static void LegacyText(LegacySlotMemo m, string panelId, string value, ref long emitted)
    {
        string key = "t|" + panelId;
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == value) return;
        m.Sent[key] = value;
        emitted++;
    }

    private static void LegacyClass(LegacySlotMemo m, string panelId, string cls, bool on, ref long emitted)
    {
        string key = "c|" + panelId + "|" + cls;
        string v = on ? "1" : "0";
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == v) return;
        m.Sent[key] = v;
        emitted++;
    }

    private static void LegacyVariant(LegacySlotMemo m, string panelId, string prefix, string? value, ref long emitted)
    {
        string key = "v|" + panelId + "|" + prefix;
        m.Sent.TryGetValue(key, out var old);
        if (!m.Force && old == value) return;
        if (old is not null && old != value) emitted++;
        if (value is null) m.Sent.Remove(key);
        else
        {
            m.Sent[key] = value;
            emitted++;
        }
    }

    private static void LegacyKey(LegacySlotMemo m, PlayerButtons buttons, PlayerButtons flag, string id, ref long emitted)
        => LegacyClass(m, id, "on", (buttons & flag) != 0, ref emitted);

    private static string LegacyPos(int v) => Math.Clamp(v, 0, 15).ToString();

    private static string LegacyVerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };

    private static string LegacyVerdictText(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "ACCURATE",
        ShotVerdict.Recovering => "RECOIL",
        ShotVerdict.Moving => "MOVING",
        _ => "AIRBORNE",
    };

    private sealed class LegacySlotMemo
    {
        public readonly Dictionary<string, string> Sent = new();
        public bool Force = true;
    }

    private struct CountingLayoutSink : ILayoutHudSink
    {
        private long _hash;
        private long _calls;

        public CountingLayoutSink()
        {
            _hash = 17;
            _calls = 0;
        }

        public void SetText(int slot, CounterStrikeSharp.API.Core.CCSPlayerController? player, string panelId, string value)
            => _calls++;

        public void SetHasClass(int slot, CounterStrikeSharp.API.Core.CCSPlayerController? player, string panelId, string className, bool on)
            => _calls++;

        public long Checksum() => unchecked(_hash * 31 + _calls);
    }

    private readonly record struct Result(
        string Name, int OperationsPerPass, int Inner,
        double MedianMs, double P25Ms, double P75Ms, double MinMs, double MaxMs, double P95Ms,
        long MedianAllocatedBytes, double NsPerUpdate, double BytesPerUpdate, long Checksum);

    private readonly record struct InputFrame(PlayerButtons Buttons, float Speed, bool Slow, bool OnGround, bool Ducked, bool InRecoil, int ShotRevision, bool NoAccuracy)
    {
        public static InputFrame[] CreateAll()
        {
            var frames = new InputFrame[PlayerCount * Ticks];
            int cursor = 0;
            for (int tick = 0; tick < Ticks; tick++)
            {
                for (int p = 0; p < PlayerCount; p++, cursor++)
                {
                    // Smooth 192-tick run/stop triangle gives changing rounded speeds and gauge cells every tick.
                    int phase = (tick + p * 9) % 192;
                    int ramp = phase <= 96 ? phase : 192 - phase;
                    float speed = MathF.Min(245f, ramp * 2.55f + ((tick + p) % 5) * 0.25f);
                    bool duck = (tick / 37 + p) % 11 == 0;
                    if (duck) speed *= 0.34f;
                    bool air = p % 7 == 0 && tick % 173 is > 118 and < 151;
                    bool slow = p % 4 == 1 && (tick / 83) % 3 == 1;
                    bool recoil = p % 2 == 0 && (tick / 23 + p) % 5 < 2;

                    PlayerButtons buttons = 0;
                    int move = (tick / 31 + p) % 6;
                    if (move is 1 or 2) buttons |= PlayerButtons.Forward;
                    if (move is 2 or 3) buttons |= PlayerButtons.Moveleft;
                    if (move is 3 or 4) buttons |= PlayerButtons.Back;
                    if (move is 4 or 5) buttons |= PlayerButtons.Moveright;
                    if ((tick / 97 + p) % 4 == 0) buttons |= PlayerButtons.Speed;
                    if (duck) buttons |= PlayerButtons.Duck;
                    if (air) buttons |= PlayerButtons.Jump;
                    if ((tick / 19 + p) % 7 == 0) buttons |= PlayerButtons.Attack;
                    if ((tick / 43 + p) % 9 == 0) buttons |= PlayerButtons.Attack2;

                    frames[cursor] = new InputFrame(buttons, speed, slow, !air, duck, recoil, (tick / 128 + p) & 1, p == 6 && (tick / 211) % 2 == 0);
                }
            }
            return frames;
        }
    }
}
