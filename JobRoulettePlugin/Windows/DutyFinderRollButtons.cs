using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace JobRoulettePlugin;

internal sealed partial class DutyFinderRollButtons : IDisposable
{
    private const uint RouletteNameNodeId = 6;
    private const uint RequiredLevelNodeId = 19;
    private const float ButtonSize = 18;
    private const float RoleIconSpace = 20;

    private const ImGuiWindowFlags ButtonWindowFlags = ImGuiWindowFlags.NoDecoration
        | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove
        | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;

    private static readonly string DieIcon = FontAwesomeIcon.DiceD6.ToIconString();

    private readonly IGameGui gameGui;
    private readonly IFramework framework;
    private readonly Action<RouletteDefinition> roll;
    private readonly Dictionary<string, RouletteDefinition> roulettesByCategory = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RollButton> visibleButtons = new(RouletteCatalog.All.Count);
    private volatile RollButton[] buttons = [];
    private volatile bool disposed;

    public DutyFinderRollButtons(IGameGui gameGui, IFramework framework, IDataManager dataManager, Action<RouletteDefinition> roll)
    {
        this.gameGui = gameGui;
        this.framework = framework;
        this.roll = roll;

        var sheet = dataManager.GetExcelSheet<ContentRoulette>();
        foreach (var roulette in RouletteCatalog.All)
        {
            if (sheet is null || !sheet.TryGetRow(RouletteCatalog.RowIds[roulette.Type], out var row))
            {
                continue;
            }

            var category = row.Category.ExtractText();
            var normalized = NormalizeName(category);
            if (normalized.Length > 0)
            {
                this.roulettesByCategory.TryAdd(category, roulette);
                this.roulettesByCategory.TryAdd(normalized, roulette);
            }
        }

        this.framework.Update += this.Update;
    }

    public void Dispose()
    {
        this.disposed = true;
        this.framework.Update -= this.Update;
    }

    public void Draw()
    {
        var visibleButtons = this.buttons;
        if (visibleButtons.Length == 0)
        {
            return;
        }

        // Separate button-sized windows let mouse input reach the game between buttons.
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.WindowMinSize, Vector2.One)
            .Push(ImGuiStyleVar.WindowBorderSize, 0);
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        var iconFontSize = ImGui.GetFontSize();
        var viewport = ImGuiHelpers.MainViewport;
        foreach (var button in visibleButtons)
        {
            ImGui.SetNextWindowViewport(viewport.ID);
            ImGui.SetNextWindowPos(viewport.Pos + button.Position);
            ImGui.SetNextWindowSize(button.Size);
            var visible = ImGui.Begin($"##JobRouletteDutyFinder{button.Roulette.Type}", ButtonWindowFlags);
            try
            {
                if (!visible)
                {
                    continue;
                }

                ImGui.SetWindowFontScale(button.Size.Y * 0.7f / iconFontSize);
                if (ImGui.Button(DieIcon, button.Size))
                {
                    _ = this.framework.Run(() =>
                    {
                        if (!this.disposed)
                        {
                            this.roll(button.Roulette);
                        }
                    });
                }

                if (ImGui.IsItemHovered())
                {
                    using var tooltipFont = ImRaii.PushFont(UiBuilder.DefaultFont);
                    ImGui.SetTooltip("Roll a job for this roulette's Adventurer-in-Need role");
                }
            }
            finally
            {
                ImGui.End();
            }
        }
    }

    private unsafe void Update(IFramework _)
    {
        // Read native UI state on the framework thread and pass only managed values to Draw.
        var addon = this.gameGui.GetAddonByName<AddonContentsFinder>("ContentsFinder");
        if (addon == null || !addon->IsReady || !addon->IsVisible || addon->NumBlockingAddons != 0
            || addon->DutyList == null)
        {
            this.buttons = [];
            return;
        }

        var agent = AgentContentsFinder.Instance();
        var list = addon->DutyList;
        var listNode = (AtkResNode*)list->OwnerNode;
        if (agent == null || agent->SelectedTab != 0 || !IsVisible(listNode))
        {
            this.buttons = [];
            return;
        }

        var listTop = listNode->ScreenY;
        var listBottom = listTop + listNode->Height * listNode->Transform.M22;
        var unitManager = RaptureAtkUnitManager.Instance();
        this.visibleButtons.Clear();
        foreach (var entry in list->Items.AsSpan())
        {
            var item = entry.Value;
            if (item == null || item->IsHidden || item->Renderer == null)
            {
                continue;
            }

            var renderer = item->Renderer;
            if (!IsVisible((AtkResNode*)renderer->OwnerNode))
            {
                continue;
            }

            var name = renderer->GetTextNodeById(RouletteNameNodeId);
            var level = renderer->GetTextNodeById(RequiredLevelNodeId);
            if (name == null || level == null || !name->IsVisible() || !level->IsVisible()
                || this.FindRoulette(name->NodeText.ToString()) is not { } roulette)
            {
                continue;
            }

            // The Adventurer-in-Need icon occupies the slot directly before the level text.
            var scale = new Vector2(level->Transform.M11, level->Transform.M22);
            var size = ButtonSize * scale;
            var position = new Vector2(
                level->ScreenX - RoleIconSpace * scale.X - size.X,
                level->ScreenY + (level->Height * scale.Y - size.Y) / 2);
            if (size.X <= 0 || size.Y <= 0 || position.Y < listTop || position.Y + size.Y > listBottom)
            {
                continue;
            }

            var center = position + size / 2;
            AddonCollision collision = default;
            if (unitManager != null)
            {
                unitManager->GetAddonCollision(&collision, (short)center.X, (short)center.Y);
            }

            if (collision.UnitBase == null || collision.UnitBase == (AtkUnitBase*)addon)
            {
                this.visibleButtons.Add(new RollButton(roulette, position, size));
            }
        }

        if (!CollectionsMarshal.AsSpan(this.visibleButtons).SequenceEqual(this.buttons))
        {
            this.buttons = this.visibleButtons.ToArray();
        }
    }

    private static unsafe bool IsVisible(AtkResNode* node)
    {
        if (node == null)
        {
            return false;
        }

        for (; node != null; node = node->ParentNode)
        {
            if (!node->IsVisible() || node->IsDrawDisabled)
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeName(string name) => NonNameCharacters().Replace(name, string.Empty);

    private RouletteDefinition? FindRoulette(string name) => this.roulettesByCategory.GetValueOrDefault(name)
        ?? this.roulettesByCategory.GetValueOrDefault(NormalizeName(name));

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]")]
    private static partial Regex NonNameCharacters();

    private readonly record struct RollButton(RouletteDefinition Roulette, Vector2 Position, Vector2 Size);
}
