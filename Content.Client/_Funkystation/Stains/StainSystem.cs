using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client.Clothing;
using Content.Client.Items.Systems;
using Content.Shared._Funkystation.Stains.Components;
using Content.Shared._Funkystation.Stains.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Hands;
using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Containers;
using Content.Shared.Inventory;

namespace Content.Client._Funkystation.Stains;

public sealed partial class StainSystem : SharedStainSystem
{
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;

    private bool _showClothingStains = true;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StainableComponent, AppearanceChangeEvent>(OnAppearanceChanged);
        SubscribeLocalEvent<StainableComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<StainableComponent, GetEquipmentVisualsEvent>(OnEquipmentVisuals, after: new[] { typeof(ClientClothingSystem) });
        SubscribeLocalEvent<StainableComponent, GetInhandVisualsEvent>(OnInhandVisuals, after: new[] { typeof(ItemSystem) });
    }

    private void OnHandleState(EntityUid uid, StainableComponent component, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<SpriteComponent>(uid, out var sprite))
            RebuildIconLayers((uid, component), sprite);

        UpdateWornVisuals(uid);
    }

    private void OnAppearanceChanged(EntityUid uid, StainableComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite != null)
            RebuildIconLayers((uid, component), args.Sprite);

        UpdateWornVisuals(uid);
    }

    private void RebuildIconLayers(Entity<StainableComponent> ent, SpriteComponent sprite)
    {
        var spriteEnt = new Entity<SpriteComponent?>(ent.Owner, sprite);

        foreach (var key in ent.Comp.RevealedLayers)
            _sprite.RemoveLayer(spriteEnt, key, false);

        ent.Comp.RevealedLayers.Clear();

        var visuals = BuildVisuals(ent, ent.Comp.IconVisuals, "icon").ToList();
        if (visuals.Count == 0)
            return;

        var source = GetIconSourceLayer(sprite);
        var i = 0;
        foreach (var (key, layerData) in visuals)
        {
            if (source == null)
            {
                var index = _sprite.AddLayer(spriteEnt, layerData, null);
                _sprite.LayerMapSet(spriteEnt, key, index);
                ent.Comp.RevealedLayers.Add(key);
                continue;
            }

            var clearKey = $"stain-clear-icon-{i}";
            var maskKey = $"stain-mask-icon-{i}";
            var bloodKey = $"stain-blood-icon-{i}-{key}";

            var clearIndex = _sprite.AddLayer(spriteEnt, CreateClearLayer(source), null);
            _sprite.LayerMapSet(spriteEnt, clearKey, clearIndex);
            ent.Comp.RevealedLayers.Add(clearKey);

            var maskIndex = _sprite.AddLayer(spriteEnt, CreateMaskLayer(source), null);
            _sprite.LayerMapSet(spriteEnt, maskKey, maskIndex);
            ent.Comp.RevealedLayers.Add(maskKey);

            layerData.Shader = "StencilEqualDraw";
            var bloodIndex = _sprite.AddLayer(spriteEnt, layerData, null);
            _sprite.LayerMapSet(spriteEnt, bloodKey, bloodIndex);
            ent.Comp.RevealedLayers.Add(bloodKey);
            i++;
        }
    }

    private void UpdateWornVisuals(EntityUid uid)
    {
        if (!_container.TryGetContainingContainer((uid, null, null), out var container))
            return;

        if (!HasComp<InventoryComponent>(container.Owner))
            return;

        var ev = new VisualsChangedEvent(GetNetEntity(uid), container.ID);
        RaiseLocalEvent(container.Owner, ev);
    }

    private void OnEquipmentVisuals(EntityUid uid, StainableComponent component, ref GetEquipmentVisualsEvent args)
    {
        if (args.Slot == "mask" && TryComp<MaskComponent>(uid, out var mask) && mask.IsToggled)
            return;

        if (!_showClothingStains)
            return;

        var layers = ResolveClothingLayers(component, args.Slot);
        if (layers == null || layers.Count == 0)
            return;

        AddStainLayers(args.Layers, BuildVisuals((uid, component), layers, args.Slot).ToList(), args.Slot);
    }

    private void OnInhandVisuals(EntityUid uid, StainableComponent component, GetInhandVisualsEvent args)
    {
        var location = args.Location.ToString();
        if (!component.ItemVisuals.TryGetValue(location, out var layers))
            return;

        AddStainLayers(args.Layers, BuildVisuals((uid, component), layers, location).ToList(), location);
    }

    private static void AddStainLayers(List<(string, PrototypeLayerData)> target, List<(string, PrototypeLayerData)> visuals, string prefix)
    {
        if (visuals.Count == 0)
            return;

        var sourceLayer = FindSourceLayer(target);
        if (sourceLayer == null)
        {
            target.AddRange(visuals);
            return;
        }

        for (var i = 0; i < visuals.Count; i++)
        {
            var (bloodKey, layerData) = visuals[i];
            target.Add(($"stain-clear-{prefix}-{i}", CreateClearLayer(sourceLayer)));
            target.Add(($"stain-mask-{prefix}-{i}", CreateMaskLayer(sourceLayer)));
            layerData.Shader = "StencilEqualDraw";
            target.Add(($"stain-blood-{prefix}-{i}-{bloodKey}", layerData));
        }
    }

    private static List<PrototypeLayerData>? ResolveClothingLayers(StainableComponent component, string slot)
    {
        if (component.ClothingVisuals.TryGetValue(slot, out var layers))
            return layers;

        foreach (var (key, value) in component.ClothingVisuals)
        {
            if (string.Equals(key, slot, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        // Fallback: use icon visuals so worn sprite still shows blood when clothingVisuals are missing/mismatched.
        return component.IconVisuals.Count > 0 ? component.IconVisuals : null;
    }

    private static PrototypeLayerData? FindSourceLayer(IEnumerable<(string, PrototypeLayerData)> layers)
    {
        foreach (var (_, layer) in layers)
        {
            if (layer.CopyToShaderParameters != null)
                continue;

            return layer;
        }

        return null;
    }

    private static PrototypeLayerData CreateMaskLayer(PrototypeLayerData source)
    {
        return new PrototypeLayerData
        {
            Shader = "StencilMask",
            TexturePath = source.TexturePath,
            RsiPath = source.RsiPath,
            State = source.State,
            Scale = source.Scale,
            Rotation = source.Rotation,
            Offset = source.Offset,
            Visible = source.Visible ?? true,
            Color = source.Color,
            MapKeys = source.MapKeys == null ? null : new HashSet<string>(source.MapKeys),
            RenderingStrategy = source.RenderingStrategy,
        };
    }

    private static PrototypeLayerData CreateClearLayer(PrototypeLayerData source)
    {
        return new PrototypeLayerData
        {
            Shader = "StencilClear",
            TexturePath = source.TexturePath,
            RsiPath = source.RsiPath,
            State = source.State,
            Scale = source.Scale,
            Rotation = source.Rotation,
            Offset = source.Offset,
            Visible = source.Visible ?? true,
            Color = Color.White,
            MapKeys = source.MapKeys == null ? null : new HashSet<string>(source.MapKeys),
            RenderingStrategy = source.RenderingStrategy,
        };
    }

    private static PrototypeLayerData? GetIconSourceLayer(SpriteComponent sprite)
    {
        if (!sprite.TryGetLayer(0, out var layer))
            return null;

        var rsi = layer.RSI ?? sprite.BaseRSI;
        var state = layer.State.Name;
        if (rsi == null || string.IsNullOrEmpty(state))
            return null;

        return new PrototypeLayerData
        {
            RsiPath = rsi.Path.ToString(),
            State = state,
            Scale = layer.Scale,
            Rotation = layer.Rotation,
            Offset = layer.Offset,
            Visible = layer.Visible,
            Color = layer.Color,
        };
    }

    private IEnumerable<(string, PrototypeLayerData)> BuildVisuals(Entity<StainableComponent> ent, List<PrototypeLayerData> templates, string prefix)
    {
        if (!_showClothingStains)
            yield break;

        var fill = Math.Clamp(ent.Comp.StainFill, 0f, 1f);
        Color baseColor = ent.Comp.StainColor ?? new Color(0.5f, 0.05f, 0.05f);

        if (_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out _, out var sol))
        {
            if (ent.Comp.StainColor == null && sol.Volume > FixedPoint2.Zero)
                baseColor = sol.GetColor(_prototypeManager);

            if (sol.MaxVolume > FixedPoint2.Zero && sol.Volume > FixedPoint2.Zero)
                fill = Math.Max(fill, Math.Clamp((sol.Volume / sol.MaxVolume).Float(), 0f, 1f));
        }

        if (ent.Comp.StainColor == null)
            yield break;

        if (fill <= 0f)
            fill = 0.5f;

        var alpha = Math.Max(0.25f, fill);

        if (ent.Comp.StainStartTime != TimeSpan.Zero)
        {
            var age = (float) (Timing.CurTime - ent.Comp.StainStartTime).TotalMinutes;
            var t = Math.Clamp(age / 10f, 0f, 1f);
            var dried = new Color(0.3f, 0.04f, 0.04f);
            baseColor = Color.InterpolateBetween(baseColor, dried, t);
        }

        var color = baseColor.WithAlpha(alpha);
        for (var i = 0; i < templates.Count; i++)
        {
            var template = templates[i];
            var layer = new PrototypeLayerData
            {
                Shader = template.Shader,
                TexturePath = template.TexturePath,
                RsiPath = template.RsiPath,
                State = template.State,
                Scale = template.Scale,
                Rotation = template.Rotation,
                Offset = template.Offset,
                Visible = true,
                Color = color,
                MapKeys = template.MapKeys == null ? null : new HashSet<string>(template.MapKeys),
                RenderingStrategy = template.RenderingStrategy,
                CopyToShaderParameters = template.CopyToShaderParameters,
            };

            yield return ($"stain-{prefix}-{i}", layer);
        }
    }
}

