using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using Strafe;

namespace Strafe.GoldenTests;

/// <summary>
/// Characterization checks against outputs saved from the untouched v0.3.0 implementation.
/// Run normally to verify. Pass --write once to regenerate the golden file (review the diff!).
/// </summary>
internal static class Program
{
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
            if (e.TextHud != a.TextHud) { Console.Error.WriteLine($"Text HUD mismatch: {a.Name}"); failures++; }
            if (e.ImageHud != a.ImageHud) { Console.Error.WriteLine($"Image HUD mismatch: {a.Name}"); failures++; }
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

        if (failures != 0)
        {
            Console.Error.WriteLine($"FAILED: {failures} mismatch(es)");
            return 1;
        }

        Console.WriteLine($"PASS: {actual.Cases.Count} HUD cases and {actual.Metrics.Count} metric probes exactly match the original outputs");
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

        return new GoldenSet(cases, metrics);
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

    private sealed record GoldenSet(List<GoldenCase> Cases, List<string> Metrics);
    private sealed record GoldenCase(string Name, string TextHud, string ImageHud);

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
