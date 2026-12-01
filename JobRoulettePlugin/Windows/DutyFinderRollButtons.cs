using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Bounds = FFXIVClientStructs.FFXIV.Common.Math.Bounds;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace JobRoulettePlugin;

internal sealed partial class DutyFinderRollButtons
{
    private const uint RouletteNameNodeId = 6;

    private readonly Dictionary<string, RouletteDefinition> roulettesByCategory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<RouletteDefinition> runRoll;

    public DutyFinderRollButtons(
        ExcelSheet<ContentRoulette>? sheet,
        IReadOnlyDictionary<RouletteType, uint> rouletteRowIds,
        Action<RouletteDefinition> runRoll)
    {
        this.runRoll = runRoll;
        if (sheet is null)
        {
            return;
        }

        foreach (var roulette in RouletteCatalog.All)
        {
            if (rouletteRowIds.TryGetValue(roulette.Type, out var rowId) && sheet.TryGetRow(rowId, out var row))
            {
                this.roulettesByCategory.TryAdd(Normalize(row.Category.ExtractText()), roulette);
            }
        }
    }

    public unsafe void Draw()
    {
        var addon = Plugin.GameGui.GetAddonByName<AddonContentsFinder>("ContentsFinder");
        var agent = AgentContentsFinder.Instance();
        var manager = RaptureAtkUnitManager.Instance();
        if (addon == null || !addon->IsReady || !addon->IsVisible || agent == null || agent->SelectedTab != 0
            || manager == null || manager->FocusedAddon != &addon->AtkUnitBase)
        {
            return;
        }

        var list = addon->DutyList;
        if (list == null || list->OwnerNode == null)
        {
            return;
        }

        Bounds listBounds;
        list->OwnerNode->GetBounds(&listBounds);
        foreach (var itemPointer in list->Items.AsSpan())
        {
            var item = itemPointer.Value;
            if (item == null || item->IsHidden || item->Renderer == null || !item->Renderer->IsEnabled)
            {
                continue;
            }

            var renderer = item->Renderer;
            var rowNode = renderer->AtkDragDropInterface.ComponentNode;
            var name = renderer->GetTextNodeById(RouletteNameNodeId);
            if (rowNode == null || !rowNode->IsVisible() || name == null || !name->IsVisible()
                || !this.roulettesByCategory.TryGetValue(Normalize(name->NodeText.ToString()), out var roulette))
            {
                continue;
            }

            Bounds rowBounds;
            rowNode->GetBounds(&rowBounds);
            if (rowBounds.Height <= 0 || rowBounds.Pos1.Y < listBounds.Pos1.Y || rowBounds.Pos2.Y > listBounds.Pos2.Y)
            {
                continue;
            }

            // The list recycles row renderers. Read the current name and icon positions each frame.
            var iconLeft = FindRightmostIcon(renderer, rowBounds);
            if (iconLeft is { } x)
            {
                this.DrawButton(roulette, x, rowBounds);
            }
        }
    }

    private static unsafe int? FindRightmostIcon(AtkComponentListItemRenderer* renderer, Bounds row)
    {
        int? rightmost = null;
        var layout = &renderer->UldManager;
        for (var index = 0; index < layout->NodeListCount; index++)
        {
            var node = layout->NodeList[index];
            if (node == null || node->Type != NodeType.Image || !node->IsVisible())
            {
                continue;
            }

            Bounds icon;
            node->GetBounds(&icon);
            if (icon.Pos1.X > row.CenterX && icon.Pos2.X <= row.Pos2.X
                && icon.Width > 0 && icon.Width <= row.Height && icon.Height > 0 && icon.Height <= row.Height
                && (rightmost is null || icon.Pos1.X > rightmost))
            {
                rightmost = icon.Pos1.X;
            }
        }

        return rightmost;
    }

    private void DrawButton(RouletteDefinition roulette, int iconLeft, Bounds row)
    {
        var size = new Vector2(row.Height * 1.5f, row.Height - 2);
        var position = new Vector2(iconLeft - size.X - 2, row.Pos1.Y + 1) + ImGui.GetMainViewport().Pos;
        ImGui.SetNextWindowPos(position);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
        var visible = ImGui.Begin($"##JobRouletteDutyFinder{roulette.Type}",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoScrollWithMouse);
        if (visible)
        {
            if (ImGui.Button("Roll", size))
            {
                this.runRoll(roulette);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip($"Roll an Adventurer-in-Need job for {roulette.DisplayName}");
            }
        }

        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NonAlphanumeric();

    private static string Normalize(string name) => NonAlphanumeric().Replace(name, string.Empty);
}
