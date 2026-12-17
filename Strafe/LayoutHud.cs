using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Extensions;

namespace Strafe;

/// <summary>
/// The flicker-free HUD: one <c>custom_hud_layout</c> entity showing hud/layout/strafe_hud.xml, which players get
/// from the Strafe Workshop addon. The server cannot send markup, sizes or positions, only per-player text
/// (dialog variables) and CSS classes, so every value the HUD shows is a class or a label text.
///
/// <see cref="LayoutHudEncoder"/> remembers every value sent per slot and only issues a native setter when it
/// changes. That memo must be dropped whenever the client may have lost state: a new entity, a player taking the
/// slot, a spawn (the client may still be loading the layout), see hud/README.md.
/// </summary>
internal sealed class LayoutHud
{
    /// <summary>Full path of the layout <b>source</b>, extension included, or the client silently draws nothing.</summary>
    public const string LayoutPath = "panorama/layout/custom_game/strafe_hud.xml";
    public const int GaugeLevels = 50;  // tools/gen_hud_css.py
    public const int DotSlots = 10;     // hud/layout/strafe_hud.xml d0..d9
    public const int PosSteps = 16;     // tools/gen_hud_css.py x0..x15 / y0..y15

    private readonly Action<string> _log;
    private readonly LayoutHudEncoder<EntitySink> _encoder;
    private CCSCustomHudLayout? _entity;

    public LayoutHud(Action<string> log)
    {
        _log = log;
        _encoder = new LayoutHudEncoder<EntitySink>(new EntitySink(this));
    }

    /// <summary>
    /// Entities may be touched. Not before the first round start of a cold boot: an early entity-list call fails,
    /// and CounterStrikeSharp caches that failure for the life of the process.
    /// </summary>
    public bool WorldReady { get; set; }

    public bool HasEntity => _entity is not null && _entity.IsValid;

    // ── entity lifecycle ────────────────────────────────────────────────────────

    public void Spawn()
    {
        if (!WorldReady || HasEntity) return;
        try
        {
            // Leftovers from an earlier load or a crash: our layout, not referenced by us. Other plugins' are left alone.
            foreach (var old in Utilities.FindAllEntitiesByDesignerName<CCSCustomHudLayout>("custom_hud_layout"))
                if (old.IsValid && string.Equals(old.StrLayout, LayoutPath, StringComparison.OrdinalIgnoreCase))
                    old.Remove();

            var e = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
            if (e is null || !e.IsValid)
            {
                _log("could not create custom_hud_layout");
                return;
            }
            e.StrLayout = LayoutPath;
            e.DispatchSpawn();
            _entity = e;
            _encoder.Clear();
            _log($"hud entity {e.Index} spawned");
        }
        catch (Exception ex)
        {
            _log($"hud spawn failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Recreate the entity. Works around CS2 1.41.8.x clearing a slot's text "is set" flags when a player joins
    /// (texts stay blank until the entity is new; CounterStrikeSharp PR #1434).
    /// </summary>
    public void Rebuild()
    {
        Remove();
        Spawn();
    }

    public void Remove()
    {
        if (HasEntity) _entity!.Remove();
        Detach();
    }

    /// <summary>The map took the entity with it.</summary>
    public void Detach()
    {
        _entity = null;
        _encoder.Clear();
    }

    public void ResetSlot(int slot) => _encoder.ResetSlot(slot);

    public void ForgetSlot(int slot) => _encoder.ForgetSlot(slot);

    public void InvalidateShots(int slot) => _encoder.InvalidateShots(slot);

    // ── engine sink ─────────────────────────────────────────────────────────────

    private void ApplyText(CCSPlayerController player, string panelId, string value)
        => _entity!.SetDialogVariableStringForPlayer(player, panelId, "text", value);

    private void ApplyClass(CCSPlayerController player, string panelId, string className, bool on)
        => _entity!.SetHasClassForPlayer(player, panelId, className, on);

    // ── the HUD ─────────────────────────────────────────────────────────────────

    public void Hide(CCSPlayerController viewer)
    {
        if (!HasEntity) return;
        _encoder.Hide(viewer.Slot, viewer);
    }

    public void Push(CCSPlayerController viewer, PlayerButtons buttons, AccuracySnapshot s, List<ShotRecord> shots,
                     bool showKeys, bool showAcc, float recoveringRatio, int keysX, int keysY, int accY)
    {
        if (!HasEntity) return;
        _encoder.Push(viewer.Slot, viewer, buttons, s, shots, showKeys, showAcc, recoveringRatio, keysX, keysY, accY);
    }

    private readonly struct EntitySink : ILayoutHudSink
    {
        private readonly LayoutHud _owner;
        public EntitySink(LayoutHud owner) => _owner = owner;

        public void SetText(int slot, CCSPlayerController player, string panelId, string value)
            => _owner.ApplyText(player, panelId, value);

        public void SetHasClass(int slot, CCSPlayerController player, string panelId, string className, bool on)
            => _owner.ApplyClass(player, panelId, className, on);
    }
}
