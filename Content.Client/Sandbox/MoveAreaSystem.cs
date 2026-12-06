using System;
using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Console;
using Robust.Shared.Enums;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Client.Sandbox;

public sealed class MoveAreaSystem : EntitySystem
{
    [Dependency] private readonly IConsoleHost _console = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IInputManager _input = default!;
    [Dependency] private readonly IMapManager _map = default!;
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly InputSystem _inputSystem = default!;

    public bool Active { get; private set; }
    public NetEntity? Grid { get; private set; }
    public Vector2i? SourceCornerA { get; private set; }
    public Vector2i? SourceCornerB { get; private set; }
    public Vector2i? Destination { get; private set; }
    public bool Dragging { get; private set; }

    public event Action? StateChanged;

    private MoveAreaOverlay? _overlay;
    private bool _useWasDown;
    private bool _cancelWasDown;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new MoveAreaOverlay(this, EntityManager, _eye, _xform);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        SetActive(false);
    }

    public void SetActive(bool active)
    {
        if (Active == active)
            return;

        Active = active;
        if (Active)
        {
            if (_overlay != null && !_overlayMan.HasOverlay<MoveAreaOverlay>())
                _overlayMan.AddOverlay(_overlay);
        }
        else
        {
            if (_overlay != null)
                _overlayMan.RemoveOverlay<MoveAreaOverlay>();
            Reset();
        }

        StateChanged?.Invoke();
    }

    public void Toggle() => SetActive(!Active);

    public void Reset()
    {
        Grid = null;
        SourceCornerA = null;
        SourceCornerB = null;
        Destination = null;
        Dragging = false;
        _useWasDown = false;
        _cancelWasDown = false;
        StateChanged?.Invoke();
    }

    public (Vector2i Min, Vector2i Max)? GetSourceRect()
    {
        if (SourceCornerA == null)
            return null;

        var a = SourceCornerA.Value;
        var b = SourceCornerB ?? SourceCornerA.Value;
        return (new Vector2i(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)),
            new Vector2i(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
    }

    public bool HasSelectedSource()
    {
        return SourceCornerA != null && SourceCornerB != null && !Dragging;
    }

    public Vector2i? GetCurrentTile(out EntityUid gridUid)
    {
        gridUid = default;

        var mouse = _input.MouseScreenPosition;
        var mapPos = _eye.PixelToMap(mouse);
        if (mapPos.MapId == MapId.Nullspace)
            return null;

        if (!_map.TryFindGridAt(mapPos, out var gUid, out var g))
            return null;

        gridUid = gUid;
        return g.TileIndicesFor(mapPos);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (!Active)
            return;

        // Mode is explicit; don't block world clicks. (Window buttons are handled by UI.)

        var useDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) == BoundKeyState.Down;
        // Cancel with right click (EditorCancelPlace / UseSecondary?) - use secondary.
        var cancelDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.UseSecondary) == BoundKeyState.Down;

        if (cancelDown && !_cancelWasDown)
        {
            if (Destination != null)
                Destination = null;
            else
            {
                SourceCornerA = null;
                SourceCornerB = null;
                Dragging = false;
            }
            StateChanged?.Invoke();
        }
        _cancelWasDown = cancelDown;

        var tile = GetCurrentTile(out var gridUid);
        if (tile == null)
        {
            _useWasDown = useDown;
            return;
        }

        var netGrid = EntityManager.GetNetEntity(gridUid);

        if (useDown && !_useWasDown)
        {
            // New press.
            if (Grid != null && Grid != netGrid)
            {
                Reset();
                Grid = netGrid;
            }
            else
            {
                Grid = netGrid;
            }

            var hasSource = SourceCornerA != null && SourceCornerB != null && !Dragging;

            if (!hasSource)
            {
                if (SourceCornerA == null)
                {
                    // First corner / start drag.
                    SourceCornerA = tile.Value;
                    SourceCornerB = tile.Value;
                    Destination = null;
                    Dragging = true;
                    StateChanged?.Invoke();
                }
                else
                {
                    // Second click completes selection.
                    SourceCornerB = tile.Value;
                    Dragging = false;
                    StateChanged?.Invoke();
                }
            }
            else
            {
                // Source already selected and follows cursor: place it here.
                Destination = tile.Value;
                StateChanged?.Invoke();
                Execute();
                return;
            }
        }
        else if (useDown && Dragging && SourceCornerA != null)
        {
            if (SourceCornerB != tile.Value)
            {
                SourceCornerB = tile.Value;
                StateChanged?.Invoke();
            }
        }
        else if (!useDown && _useWasDown && Dragging)
        {
            // If user dragged to another tile, finalize as drag selection.
            // If released on same tile, keep waiting for second click.
            if (SourceCornerB != null && SourceCornerB != SourceCornerA)
            {
                Dragging = false;
                StateChanged?.Invoke();
            }
            else
            {
                // Single click - leave A set, wait for second click.
                Dragging = false;
                SourceCornerB = null;
                StateChanged?.Invoke();
            }
        }

        _useWasDown = useDown;
    }

    public bool CanExecute()
    {
        return Active && Grid != null && GetSourceRect() != null && Destination != null;
    }

    public void Execute(string? replacementTile = null)
    {
        if (!Active || Grid == null || !HasSelectedSource() || GetSourceRect() == null)
            return;

        var dst = Destination;
        if (dst == null)
        {
            var tileUnderCursor = GetCurrentTile(out var curGrid);
            if (tileUnderCursor != null && EntityManager.GetNetEntity(curGrid) == Grid)
                dst = tileUnderCursor.Value;
        }

        if (dst == null)
            return;

        var rect = GetSourceRect()!.Value;
        var tile = string.IsNullOrWhiteSpace(replacementTile) ? "ForgeFloorWastelandDesert" : replacementTile;
        var cmd = $"movearea {Grid.Value} {rect.Min.X} {rect.Min.Y} {rect.Max.X} {rect.Max.Y} {dst.Value.X} {dst.Value.Y} {tile}";
        _console.ExecuteCommand(cmd);

        // Auto-reset after transfer so the tool is ready for a new selection.
        Reset();
    }

    public void ExecuteOffset(int offsetX, int offsetY, string? replacementTile = null)
    {
        if (!Active || Grid == null || !HasSelectedSource() || GetSourceRect() == null)
            return;

        var rect = GetSourceRect()!.Value;
        var dst = new Vector2i(rect.Min.X + offsetX, rect.Min.Y + offsetY);
        var tile = string.IsNullOrWhiteSpace(replacementTile) ? "ForgeFloorWastelandDesert" : replacementTile;
        var cmd = $"movearea {Grid.Value} {rect.Min.X} {rect.Min.Y} {rect.Max.X} {rect.Max.Y} {dst.X} {dst.Y} {tile}";
        _console.ExecuteCommand(cmd);

        // Keep selection, but move it to the new position so repeated nudges work.
        var delta = new Vector2i(offsetX, offsetY);
        SourceCornerA = SourceCornerA!.Value + delta;
        SourceCornerB = SourceCornerB!.Value + delta;
        Destination = null;
        Dragging = false;
        StateChanged?.Invoke();
    }

    public string GetStatusText()
    {
        if (!Active)
            return Loc.GetString("sandbox-window-move-area-status-off");

        var rect = GetSourceRect();
        if (SourceCornerA == null)
            return Loc.GetString("sandbox-window-move-area-status-select-source");

        if (Dragging)
            return Loc.GetString("sandbox-window-move-area-status-dragging", ("grid", Grid?.ToString() ?? "?"));

        if (!HasSelectedSource() || rect == null)
            return Loc.GetString("sandbox-window-move-area-status-select-source2",
                ("x1", SourceCornerA.Value.X), ("y1", SourceCornerA.Value.Y));

        return Loc.GetString("sandbox-window-move-area-status-place",
            ("x1", rect.Value.Min.X), ("y1", rect.Value.Min.Y), ("x2", rect.Value.Max.X), ("y2", rect.Value.Max.Y));
    }
}

public sealed class MoveAreaOverlay : Overlay
{
    private readonly MoveAreaSystem _system;
    private readonly IEntityManager _ent;
    private readonly IEyeManager _eye;
    private readonly SharedTransformSystem _xform;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public MoveAreaOverlay(MoveAreaSystem system, IEntityManager ent, IEyeManager eye, SharedTransformSystem xform)
    {
        _system = system;
        _ent = ent;
        _eye = eye;
        _xform = xform;
        ZIndex = 10000;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_system.Active)
            return;

        var handle = args.WorldHandle;

        // Highlight hovered tile even before source selection / on any grid.
        var hoverTile = _system.GetCurrentTile(out var hoverGridUid);
        if (hoverTile != null && _ent.TryGetComponent<MapGridComponent>(hoverGridUid, out var hoverGrid))
        {
            var hoverXform = _ent.GetComponent<TransformComponent>(hoverGridUid);
            handle.SetTransform(_xform.GetWorldMatrix(hoverXform));
            var ht = hoverTile.Value;
            var hoverBox = new Box2(ht.X, ht.Y, ht.X + 1, ht.Y + 1);
            handle.DrawRect(hoverBox, new Color(0.2f, 0.7f, 1f, 0.10f));
            DrawBorder(handle, hoverBox, new Color(0.2f, 0.8f, 1f, 0.9f));
            handle.SetTransform(Matrix3x2.Identity);
        }

        if (_system.Grid == null)
            return;

        if (!_ent.TryGetEntity(_system.Grid.Value, out var gridUid) || gridUid == null)
            return;
        if (!_ent.TryGetComponent<MapGridComponent>(gridUid.Value, out var grid))
            return;

        var xform = _ent.GetComponent<TransformComponent>(gridUid.Value);
        handle.SetTransform(_xform.GetWorldMatrix(xform));

        var rect = _system.GetSourceRect();
        var hasSource = _system.HasSelectedSource();

        // Draw selected source (or in-progress selection).
        if (rect != null)
        {
            var a = _system.SourceCornerA!.Value;
            var b = _system.SourceCornerB ?? a;
            if (_system.SourceCornerB == null)
            {
                // When waiting for second click, show live preview from A to cursor.
                var tile = _system.GetCurrentTile(out var cg);
                if (tile != null && _ent.GetNetEntity(cg) == _system.Grid)
                    b = tile.Value;
            }

            var min = new Vector2i(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            var max = new Vector2i(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            var box = new Box2(min.X, min.Y, max.X + 1, max.Y + 1);
            handle.DrawRect(box, new Color(0.2f, 1f, 0.2f, 0.18f));
            DrawBorder(handle, box, new Color(0.3f, 1f, 0.3f, 1f));

            // Destination preview follows cursor only after source is fully selected.
            if (hasSource)
            {
                var dstTile = _system.GetCurrentTile(out var curGrid2);
                if (dstTile != null && _ent.GetNetEntity(curGrid2) == _system.Grid)
                {
                    var dst = dstTile.Value;
                    var size = max - min + Vector2i.One;
                    var dstBox = new Box2(dst.X, dst.Y, dst.X + size.X, dst.Y + size.Y);
                    handle.DrawRect(dstBox, new Color(1f, 0.9f, 0.2f, 0.18f));
                    DrawBorder(handle, dstBox, new Color(1f, 0.95f, 0.3f, 1f));
                }
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
    }

    private static void DrawBorder(DrawingHandleWorld handle, Box2 box, Color color)
    {
        const float t = 0.06f;
        handle.DrawRect(new Box2(box.Left, box.Bottom, box.Right, box.Bottom + t), color);
        handle.DrawRect(new Box2(box.Left, box.Top - t, box.Right, box.Top), color);
        handle.DrawRect(new Box2(box.Left, box.Bottom, box.Left + t, box.Top), color);
        handle.DrawRect(new Box2(box.Right - t, box.Bottom, box.Right, box.Top), color);
    }
}