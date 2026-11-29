using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace JobRoulettePlugin;

public sealed class MainWindow : Window
{
    private static readonly (string Label, string Argument)[] JobRolls =
    [
        ("Random Job", ""),
        ("XP (Below Level Cap)", "xp"),
    ];

    private static readonly (string Label, string Argument)[] RoleRolls =
    [
        ("Tank", "tank"),
        ("Healer", "healer"),
        ("Support", "support"),
        ("DPS", "dps"),
        ("Melee DPS", "melee"),
        ("Physical Ranged DPS", "ranged"),
        ("Magical Ranged DPS", "caster"),
    ];

    private static readonly (string Label, string Argument)[] DutyRolls = RouletteCatalog.All
        .Select(roulette => (roulette.DisplayName.Replace("Duty Roulette: ", ""), roulette.Aliases[0]))
        .ToArray();

    private readonly Action<string> runRoll;
    private readonly Action openSettings;

    public MainWindow(Action<string> runRoll, Action openSettings)
        : base("Job Roulette")
    {
        this.runRoll = runRoll;
        this.openSettings = openSettings;
        this.Size = new Vector2(430, 415);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 240),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        if (ImGui.Button("Settings"))
        {
            this.openSettings();
        }

        ImGui.SameLine();
        ImGui.TextWrapped("Change what /jr and /jobroulette do under Default slash command in Settings.");

        this.DrawRolls("Job Rolls", JobRolls);
        this.DrawRolls("Role Rolls", RoleRolls);
        this.DrawRolls("Adventurer in Need", DutyRolls);
    }

    private void DrawRolls(string heading, (string Label, string Argument)[] rolls)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(heading);
        ImGui.Separator();
        if (!ImGui.BeginTable(heading, 2, ImGuiTableFlags.SizingStretchSame))
        {
            return;
        }

        foreach (var (label, argument) in rolls)
        {
            ImGui.TableNextColumn();
            if (ImGui.Button(label, new Vector2(-1, 0)))
            {
                this.runRoll(argument);
            }
        }

        ImGui.EndTable();
    }
}
