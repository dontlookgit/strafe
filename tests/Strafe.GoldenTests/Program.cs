using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.CompilerServices;
using CounterStrikeSharp.API;
using Strafe;

namespace Strafe.GoldenTests;

/// <summary>
/// Characterization checks against outputs saved from the untouched v0.3.0 implementation.
/// Run normally to verify. Pass --write once to regenerate the golden file (review the diff!).
/// </summary>
internal static class Program
{
    private static readonly CounterStrikeSharp.API.Core.CCSPlayerController TestPlayer =
        (CounterStrikeSharp.API.Core.CCSPlayerController)RuntimeHelpers.GetUninitializedObject(
            typeof(CounterStrikeSharp.API.Core.CCSPlayerController));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private static int Main(string[] args)
    {
        bool write = args.Contains("--write", StringComparer.OrdinalIgnoreCase);
        string goldenPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "golden", "hud-golden.json"));
        var actual = CreateActual();

        if (write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(goldenPath)!);
            File.WriteAllText(goldenPath, JsonSerializer.Serialize(actual, JsonOptions) + "\n");
            Console.WriteLine($"Wrote {actual.Cases.Count} HUD cases and {actual.Metrics.Count} metric probes to {goldenPath}");
            return 0;
        }

        if (!File.Exists(goldenPath))
        {
            Console.Error.WriteLine($"Missing golden file: {goldenPath}. Run with --write against the reference implementation.");
            return 2;
        }

        var expected = JsonSerializer.Deserialize<GoldenSet>(File.ReadAllText(goldenPath), JsonOptions)
                       ?? throw new InvalidOperationException("Golden file could not be parsed");

        int failures = 0;
        if (expected.Cases.Count != actual.Cases.Count)
        {
            Console.Error.WriteLine($"Case count changed: expected {expected.Cases.Count}, actual {actual.Cases.Count}");
            failures++;
        }

        for (int i = 0; i < Math.Min(expected.Cases.Count, actual.Cases.Count); i++)
        {
            var e = expected.Cases[i];
            var a = actual.Cases[i];
            if (e.Name != a.Name) { Console.Error.WriteLine($"Case {i} name: {e.Name} != {a.Name}"); failures++; }
            if (e.TextHud != a.TextHud) { Console.Error.WriteLine($"Text HUD mismatch: {a.Name}\n{FirstDifference(e.TextHud, a.TextHud)}"); failures++; }
            if (e.ImageHud != a.ImageHud) { Console.Error.WriteLine($"Image HUD mismatch: {a.Name}\n{FirstDifference(e.ImageHud, a.ImageHud)}"); failures++; }
        }

        for (int i = 0; i < Math.Min(expected.Metrics.Count, actual.Metrics.Count); i++)
        {
            var e = expected.Metrics[i];
            var a = actual.Metrics[i];
            if (e != a)
            {
                Console.Error.WriteLine($"Metric mismatch at {i}: expected {e}, actual {a}");
                failures++;
            }
        }
        if (expected.Metrics.Count != actual.Metrics.Count)
        {
            Console.Error.WriteLine($"Metric count changed: expected {expected.Metrics.Count}, actual {actual.Metrics.Count}");
            failures++;
        }
        for (int i = 0; i < Math.Min(expected.LayoutEvents.Count, actual.LayoutEvents.Count); i++)
        {
            if (expected.LayoutEvents[i] != actual.LayoutEvents[i])
            {
                Console.Error.WriteLine($"Layout event mismatch at {i}: expected '{expected.LayoutEvents[i]}', actual '{actual.LayoutEvents[i]}'");
                failures++;
                break;
            }
        }
        if (expected.LayoutEvents.Count != actual.LayoutEvents.Count)
        {
            Console.Error.WriteLine($"Layout event count changed: expected {expected.LayoutEvents.Count}, actual {actual.LayoutEvents.Count}");
            failures++;
        }

        if (failures != 0)
        {
            Console.Error.WriteLine($"FAILED: {failures} mismatch(es)");
            return 1;
        }

        int leakFailures = RunMemoryStress();
        if (leakFailures != 0)
        {
            Console.Error.WriteLine($"FAILED: {leakFailures} memory-lifetime check(s)");
            return 1;
        }

        Console.WriteLine($"PASS: {actual.Cases.Count} HUD cases, {actual.Metrics.Count} metric probes, and {actual.LayoutEvents.Count} layout events exactly match the original outputs");
        Console.WriteLine("PASS: slot-churn retention check returned to zero memo entries and flat managed heap");
        return 0;
    }

    private static GoldenSet CreateActual()
    {
        var profiles = new (string Name, AccuracySnapshot Snapshot)[]
        {
            ("none", Snapshot("none", false, false, 0, 250, 85, 237.5f, 1, false, false, false, 0, 0, 0, 0, 0)),
            ("pistol", Snapshot("pistol", true, true, 0, 250, 85, 237.5f, 1, false, false, false, 0.005f, 0, 0, 0, 0)),
            ("rifle-run", Snapshot("rifle-run", true, true, 178.4f, 250, 85, 237.5f, 1, false, false, true, 0.005f, 0, 0.0091f, 0, 2.25f)),
            ("smg-tagged", Snapshot("smg-tagged", true, true, 54.6f, 240, 81.6f, 228, 0.5f, false, false, false, 0.008f, 0.0015f, 0.0003f, 0, 0.75f)),
            ("awp-air", Snapshot("awp-air", true, false, 112.2f, 200, 68, 190, 1, false, true, true, 0.002f, 0.0042f, 0, 0.025f, 0)),
            ("duck-recoil", Snapshot("duck-recoil", true, true, 0, 250, 85, 237.5f, 1, true, false, false, 0.004f, 0.012f, 0, 0, 6.5f)),
            ("shotgun-max", Snapshot("shotgun-max", true, true, 249.9f, 250, 85, 237.5f, 0.87f, false, false, false, 0.018f, 0.002f, 0.014f, 0, 0)),
            ("machine", Snapshot("machine", true, true, 86.1f, 220, 74.8f, 209, 1, false, false, true, 0.012f, 0.004f, 0.0001f, 0, 1.25f)),
        };
        var buttonPatterns = new[]
        {
            (PlayerButtons)0,
            PlayerButtons.Forward,
            PlayerButtons.Moveleft | PlayerButtons.Attack,
            PlayerButtons.Back | PlayerButtons.Speed | PlayerButtons.Duck,
            PlayerButtons.Moveright | PlayerButtons.Attack2 | PlayerButtons.Jump,
            PlayerButtons.Forward | PlayerButtons.Moveleft | PlayerButtons.Back | PlayerButtons.Moveright |
            PlayerButtons.Speed | PlayerButtons.Duck | PlayerButtons.Jump | PlayerButtons.Attack | PlayerButtons.Attack2,
        };

        var cases = new List<GoldenCase>();
        int variant = 0;
        foreach (bool showKeys in new[] { true, false })
        foreach (bool showAccuracy in new[] { true, false })
        {
            if (!showKeys && !showAccuracy) continue;
            foreach (var profile in profiles)
            {
                for (int shotCase = 0; shotCase < 5; shotCase++)
                {
                    var buttons = buttonPatterns[(variant + shotCase) % buttonPatterns.Length];
                    var snapshot = AccuracyModel.Clone(profile.Snapshot);
                    var shots = BuildShots(shotCase, profile.Snapshot.IsGun);
                    float ratio = (variant & 1) == 0 ? 0.25f : 0.6f;
                    string baseUrl = (variant & 2) == 0 ? "https://cdn.example.test/hud" : "https://cdn.example.test/hud/";
                    cases.Add(new GoldenCase(
                        $"{profile.Name}-keys{(showKeys ? 1 : 0)}-acc{(showAccuracy ? 1 : 0)}-shots{shotCase}",
                        HudRenderer.Build(buttons, snapshot, shots, showKeys, showAccuracy, ratio),
                        ImageHud.Build(baseUrl, buttons, snapshot, shots, 10, showKeys, showAccuracy, ratio)));
                    variant++;
                }
            }
        }

        var metrics = new List<string>();
        foreach (var profile in profiles)
        {
            foreach (bool includeRecoil in new[] { false, true })
            {
                var s = AccuracyModel.Clone(profile.Snapshot);
                s.IncludeRecoil = includeRecoil;
                var clone = AccuracyModel.Clone(s);
                metrics.Add($"{profile.Name}|recoil={includeRecoil}|verdict={s.Verdict(0.25f)}|quality={s.Quality:R}|total={s.TotalInaccuracy:R}|clone=" +
                            $"{clone.Weapon},{clone.IsGun},{clone.Speed:R},{clone.MaxSpeed:R},{clone.AccurateSpeed:R},{clone.FullMoveSpeed:R}," +
                            $"{clone.VelocityModifier:R},{clone.OnGround},{clone.Ducked},{clone.Scoped},{clone.BaseInaccuracy:R}," +
                            $"{clone.PenaltyInaccuracy:R},{clone.MoveInaccuracy:R},{clone.AirInaccuracy:R},{clone.RecoilIndex:R},{clone.IncludeRecoil}");
            }
        }

        var layoutEvents = RunActualLayoutScenario();
        return new GoldenSet(cases, metrics, layoutEvents);
    }

    private static List<ShotRecord> BuildShots(int shotCase, bool isGun)
    {
        int count = shotCase switch { 0 => 0, 1 => 1, 2 => 3, 3 => 7, _ => 10 };
        var records = new List<ShotRecord>(count);
        var verdicts = new[] { ShotVerdict.Accurate, ShotVerdict.Moving, ShotVerdict.Recovering, ShotVerdict.Airborne };
        for (int i = 0; i < count; i++)
        {
            var state = new AccuracySnapshot
            {
                Weapon = isGun ? (i % 2 == 0 ? "ak47" : "deagle") : "",
                IsGun = isGun,
                Speed = 17.4f + i * 23.7f,
                MaxSpeed = 250,
                AccurateSpeed = 85,
                FullMoveSpeed = 237.5f,
                VelocityModifier = i == 4 ? 0.5f : 1,
                OnGround = verdicts[(i + shotCase) % verdicts.Length] != ShotVerdict.Airborne,
                Ducked = i % 3 == 1,
                BaseInaccuracy = isGun ? 0.0045f : 0,
                PenaltyInaccuracy = isGun ? i * 0.00041f : 0,
                MoveInaccuracy = isGun ? i * 0.00017f : 0,
                AirInaccuracy = i % 4 == 3 ? 0.02f : 0,
                IncludeRecoil = (i & 1) == 1,
            };
            bool engine = count >= 7 && i is 2 or 6;
            records.Add(new ShotRecord
            {
                State = state,
                Verdict = verdicts[(i + shotCase) % verdicts.Length],
                Tick = 1000 + i * 7 + shotCase,
                ShotInSpray = i + 1 + shotCase * 2,
                HasEngineData = engine,
                EngineTotal = engine ? 0.0058f + i * 0.0003f : 0,
                EngineMove = engine ? 0.0017f : 0,
                EngineAir = engine && i == 6 ? 0.02f : 0,
                EngineInAir = i == 6,
                EngineRecoilIndex = engine ? 1.5f : 0,
                AimPunchPitch = engine && i == 6 ? 1.25f : 0,
                AimPunchYaw = engine && i == 6 ? -0.45f : 0,
                HitVictim = engine ? $"Victim-{i}" : null,
            });
        }
        return records;
    }

    private static List<string> RunActualLayoutScenario()
    {
        var sink = new RecordingLayoutSink();
        var encoder = new LayoutHudEncoder<RecordingLayoutSink>(sink);
        RunLayoutScenario(
            (slot, buttons, snapshot, shots, showKeys, showAcc, ratio, x, y, accY) =>
                encoder.Push(slot, TestPlayer, buttons, snapshot, shots, showKeys, showAcc, ratio, x, y, accY),
            slot => encoder.Hide(slot, TestPlayer),
            slot => encoder.ResetSlot(slot),
            slot => encoder.ForgetSlot(slot),
            slot => encoder.InvalidateShots(slot));
        return encoder.Sink.Events;
    }

    private static void RunLayoutScenario(
        Action<int, PlayerButtons, AccuracySnapshot, List<ShotRecord>, bool, bool, float, int, int, int> push,
        Action<int> hide, Action<int> reset, Action<int> forget, Action<int> shotsChanged)
    {
        var baseSnap = Snapshot("ak47", true, true, 84.6f, 250, 85, 237.5f, 1, false, false, false, 0.005f, 0.001f, 0.002f, 0, 1.25f);
        var shots = BuildShots(4, true);
        const float ratio = 0.25f;
        int s = 0;

        push(s, PlayerButtons.Forward | PlayerButtons.Attack, baseSnap, shots, true, true, ratio, 3, 6, 5);
        push(s, PlayerButtons.Forward | PlayerButtons.Attack, baseSnap, shots, true, true, ratio, 3, 6, 5); // unchanged
        baseSnap.Speed = 84.8f; // same rounded speed, quality/gauge may move
        push(s, PlayerButtons.Forward | PlayerButtons.Speed, baseSnap, shots, true, true, ratio, 3, 6, 5);
        baseSnap.Speed = 178.4f;
        baseSnap.VelocityModifier = 0.5f;
        baseSnap.PenaltyInaccuracy = 0.012f;
        push(s, PlayerButtons.Moveleft | PlayerButtons.Duck | PlayerButtons.Jump | PlayerButtons.Attack2, baseSnap, shots, true, true, ratio, 9, 15, 0);
        push(s, 0, baseSnap, shots, false, true, ratio, 9, 15, 0);
        hide(s);
        push(s, PlayerButtons.Moveleft | PlayerButtons.Duck, baseSnap, shots, true, true, ratio, 9, 15, 0);
        push(s, PlayerButtons.Duck, baseSnap, shots, false, false, ratio, 9, 15, 0);
        hide(s);
        push(s, PlayerButtons.Duck, baseSnap, shots, true, true, ratio, 20, -4, 99); // clamped positions
        reset(s);
        push(s, PlayerButtons.Duck, baseSnap, shots, true, true, ratio, 20, -4, 99);

        shots.Clear();
        shotsChanged(s);
        push(s, PlayerButtons.Duck, baseSnap, shots, true, true, ratio, 20, -4, 99);
        shots.Add(BuildShot(ShotVerdict.Accurate, 1, false));
        shotsChanged(s);
        push(s, PlayerButtons.Duck, baseSnap, shots, true, true, ratio, 20, -4, 99);
        for (int i = 1; i < 12; i++) shots.Add(BuildShot((ShotVerdict)(i % 4), i + 1, i == 11));
        while (shots.Count > 10) shots.RemoveAt(0);
        shotsChanged(s);
        push(s, 0, baseSnap, shots, true, true, ratio, 20, -4, 99);
        shots[4].HasEngineData = true;
        shots[4].AimPunchPitch = 0.8f;
        shotsChanged(s);
        push(s, 0, baseSnap, shots, true, true, ratio, 20, -4, 99);
        shots[^1].HasEngineData = true;
        shots[^1].AimPunchPitch = 1.25f;
        shots[^1].AimPunchYaw = -0.45f;
        shotsChanged(s);
        push(s, 0, baseSnap, shots, true, true, ratio, 20, -4, 99);

        var noGun = Snapshot("", false, true, 36.2f, 250, 85, 237.5f, 1, false, false, false, 0, 0, 0, 0, 0);
        push(s, 0, noGun, shots, true, true, ratio, 20, -4, 99);
        reset(s);
        push(s, 0, noGun, shots, true, true, ratio, 20, -4, 99);
        push(s, 0, baseSnap, shots, true, true, ratio, 20, -4, 99);

        forget(s);
        push(s, 0, baseSnap, shots, true, true, ratio, 20, -4, 99);
        for (int slot = 1; slot <= 4; slot++)
        {
            var snap = AccuracyModel.Clone(baseSnap);
            snap.Speed = slot * 37.3f;
            snap.VelocityModifier = slot == 3 ? 0.67f : 1;
            push(slot, slot % 2 == 0 ? PlayerButtons.Forward : PlayerButtons.Back, snap, BuildShots(slot, slot != 2), slot != 4, true, ratio, slot, 16 - slot, slot);
        }
        hide(3);
        forget(2);
    }

    private static ShotRecord BuildShot(ShotVerdict verdict, int index, bool hit)
    {
        var state = new AccuracySnapshot
        {
            Weapon = "ak47",
            IsGun = true,
            Speed = 20f + index * 13f,
            MaxSpeed = 250,
            AccurateSpeed = 85,
            FullMoveSpeed = 237.5f,
            VelocityModifier = 1,
            OnGround = verdict != ShotVerdict.Airborne,
            BaseInaccuracy = 0.005f,
            PenaltyInaccuracy = 0.001f * index,
            MoveInaccuracy = 0.002f,
            AirInaccuracy = 0.02f,
            IncludeRecoil = true,
        };
        return new ShotRecord
        {
            State = state,
            Verdict = verdict,
            Tick = 100 + index,
            ShotInSpray = index,
            HasEngineData = hit,
            EngineTotal = hit ? 0.007f : 0,
            AimPunchPitch = hit ? 0.2f : 0,
        };
    }

    private sealed record GoldenSet(List<GoldenCase> Cases, List<string> Metrics, List<string> LayoutEvents);
    private sealed record GoldenCase(string Name, string TextHud, string ImageHud);

    private static string FirstDifference(string expected, string actual)
    {
        int length = Math.Min(expected.Length, actual.Length);
        int index = 0;
        while (index < length && expected[index] == actual[index]) index++;
        int start = Math.Max(0, index - 35);
        int expectedEnd = Math.Min(expected.Length, index + 70);
        int actualEnd = Math.Min(actual.Length, index + 70);
        return $"  index {index} (expected len {expected.Length}, actual {actual.Length})\n" +
               $"  expected: {expected[start..expectedEnd]}\n" +
               $"  actual:   {actual[start..actualEnd]}";
    }

    private static int RunMemoryStress()
    {
        const int slots = 64;
        int failures = 0;
        var sink = new NullLayoutSink();
        var encoder = new LayoutHudEncoder<NullLayoutSink>(sink);
        var snapshot = Snapshot("ak47", true, true, 142.6f, 250, 85, 237.5f, 1, false, false, true, 0.005f, 0.004f, 0.006f, 0, 1.25f);
        var shots = BuildShots(4, true);

        encoder.ResetSlot(0);
        encoder.InvalidateShots(0);
        encoder.ForgetSlot(0);
        if (encoder.MemoCount != 0) failures++;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetTotalMemory(forceFullCollection: true);

        for (int cycle = 0; cycle < 20_000; cycle++)
        {
            int slot = cycle % slots;
            encoder.ResetSlot(slot);
            encoder.Push(slot, TestPlayer, PlayerButtons.Forward | PlayerButtons.Attack, snapshot, shots,
                true, true, 0.25f, slot % 16, (slot + 3) % 16, slot % 16);
            encoder.InvalidateShots(slot);
            encoder.ForgetSlot(slot);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long after = GC.GetTotalMemory(forceFullCollection: true);
        if (encoder.MemoCount != 0) failures++;
        if (after - before > 256 * 1024) failures++;

        for (int slot = 0; slot < slots; slot++)
            encoder.Push(slot, TestPlayer, PlayerButtons.Back, snapshot, shots, true, true, 0.25f, slot % 16, 2, 3);
        if (encoder.MemoCount != slots) failures++;
        for (int slot = 0; slot < slots; slot++) encoder.ForgetSlot(slot);
        if (encoder.MemoCount != 0) failures++;

        encoder.Push(7, TestPlayer, 0, snapshot, shots, true, true, 0.25f, 0, 0, 0);
        encoder.Clear();
        if (encoder.MemoCount != 0) failures++;

        // Rebuilding the layout entity clears the memo and must resend the complete visible state.
        var resetSink = new RecordingLayoutSink();
        var resetEncoder = new LayoutHudEncoder<RecordingLayoutSink>(resetSink);
        resetEncoder.Push(0, TestPlayer, PlayerButtons.Forward, snapshot, shots, true, true, 0.25f, 3, 6, 5);
        int firstPushEvents = resetEncoder.Sink.Events.Count;
        resetEncoder.Clear();
        resetEncoder.Push(0, TestPlayer, PlayerButtons.Forward, snapshot, shots, true, true, 0.25f, 3, 6, 5);
        if (resetEncoder.Sink.Events.Count != firstPushEvents * 2) failures++;

        // Exact equivalence of the allocation-free normalizer over representative schema names.
        string[] names =
        [
            "weapon_ak47", "weapon_awp", "weapon_m4a1_silencer", "weapon_weapon_test",
            "ak47", "", "weapon_", "WEAPON_ak47",
        ];
        foreach (string raw in names)
        {
            string expected = raw.Replace("weapon_", "");
            string first = AccuracyModel.NormalizeWeaponName(raw, "");
            string reused = AccuracyModel.NormalizeWeaponName(raw, first);
            first = AccuracyModel.NormalizeWeaponName(raw, first);
            if (first != expected || reused != expected) failures++;
        }

        // The hot lookup tables use MathF.Round to bucket a value before reusing a preformatted string. Verify that
        // this is byte-for-byte equivalent to original floating-point "0" formatting across dense fractional values
        // (including half-way cases).
        for (int i = -10_240; i <= 102_400; i++)
        {
            float value = i / 100f;
            int bucket = LayoutHudEncoder<NullLayoutSink>.Rounded(value);
            if (float.IsNegative(value)) continue; // negative signed-zero output uses the original formatter fallback
            if (!string.Equals(value.ToString("0", System.Globalization.CultureInfo.CurrentCulture),
                               bucket.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Rounding parity mismatch: value={value:R}, bucket={bucket}, formatted={value.ToString("0", System.Globalization.CultureInfo.CurrentCulture)}");
                failures++;
                break;
            }
        }

        return failures;
    }

    private struct RecordingLayoutSink : ILayoutHudSink
    {
        public List<string> Events;
        public RecordingLayoutSink() => Events = new();

        public void SetText(int slot, CounterStrikeSharp.API.Core.CCSPlayerController player, string panelId, string value)
        {
            if (player is null) throw new ArgumentNullException(nameof(player));
            Events.Add($"T\t{slot}\t{panelId}\t{value}");
        }

        public void SetHasClass(int slot, CounterStrikeSharp.API.Core.CCSPlayerController player, string panelId, string className, bool on)
        {
            if (player is null) throw new ArgumentNullException(nameof(player));
            Events.Add($"C\t{slot}\t{panelId}\t{className}\t{(on ? "1" : "0")}");
        }
    }

    private struct NullLayoutSink : ILayoutHudSink
    {
        public void SetText(int slot, CounterStrikeSharp.API.Core.CCSPlayerController player, string panelId, string value) { }
        public void SetHasClass(int slot, CounterStrikeSharp.API.Core.CCSPlayerController player, string panelId, string className, bool on) { }
    }

    private static AccuracySnapshot Snapshot(
        string weapon, bool isGun, bool onGround, float speed, float maxSpeed, float accurateSpeed, float fullMoveSpeed,
        float velocityModifier, bool ducked, bool scoped, bool includeRecoil, float baseInaccuracy,
        float penaltyInaccuracy, float moveInaccuracy, float airInaccuracy, float recoilIndex) => new()
    {
        IsGun = isGun,
        Weapon = weapon,
        Speed = speed,
        MaxSpeed = maxSpeed,
        AccurateSpeed = accurateSpeed,
        FullMoveSpeed = fullMoveSpeed,
        VelocityModifier = velocityModifier,
        OnGround = onGround,
        Ducked = ducked,
        Scoped = scoped,
        IncludeRecoil = includeRecoil,
        BaseInaccuracy = baseInaccuracy,
        PenaltyInaccuracy = penaltyInaccuracy,
        MoveInaccuracy = moveInaccuracy,
        AirInaccuracy = airInaccuracy,
        RecoilIndex = recoilIndex,
    };
}
