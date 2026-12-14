using System.Drawing;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;

namespace PassiveSkillTreePlanter;

public class PassiveSkillTreePlanterSettings : ISettings
{
    [IgnoreMenu]
    public string SelectedBuild { get; set; } = string.Empty;

    [IgnoreMenu]
    public string SelectedAtlasBuild { get; set; } = string.Empty;

    [IgnoreMenu]
    public string SelectedEditBuild { get; set; } = string.Empty;

    [IgnoreMenu]
    public string LastSelectedCharacterUrl { get; set; }

    [IgnoreMenu]
    public string LastSelectedAtlasUrl { get; set; }

    [IgnoreMenu]
    public string TreeDataVersion { get; set; } = "0_5";

    [Menu("Ignore campaign bonuses", "Allocated passives that aren't part of the passive tree (e.g. Fire Tattoo of Ngamahu) aren't drawn, counted as wrong, refunded or exported")]
    public ToggleNode IgnoreCampaignBonuses { get; set; } = new ToggleNode(true);

    /// <summary>Comma separated, case-insensitive name fragments of allocated passives to treat as campaign bonuses</summary>
    [IgnoreMenu]
    public string CampaignBonusNamePatterns { get; set; } = "Tattoo";

    public RangeNode<int> LineWidth { get; set; } = new RangeNode<int>(3, 0, 5);

    [Menu("Ring thickness")]
    public RangeNode<int> RingThickness { get; set; } = new RangeNode<int>(3, 1, 8);

    [Menu("Ring size", "Multiplier applied to the in-game node size")]
    public RangeNode<float> RingScale { get; set; } = new RangeNode<float>(0.8f, 0.3f, 2f);

    [Menu("Curved lines", "Draw connections along their orbit arcs (character tree only)")]
    public ToggleNode CurvedLines { get; set; } = new ToggleNode(true);

    public ColorNode PickedBorderColor { get; set; } = new ColorNode(Color.Gray);
    public ColorNode UnpickedBorderColor { get; set; } = new ColorNode(Color.Green);
    public ColorNode WrongPickedBorderColor { get; set; } = new ColorNode(Color.Red);

    public ToggleNode ShowControlPanel { get; set; } = new ToggleNode(true);
    public ToggleNode SaveChangesAutomatically { get; set; } = new ToggleNode(true);

    [Menu("Operate tree: click delay (ms)")]
    public RangeNode<int> OperateClickDelay { get; set; } = new RangeNode<int>(100, 30, 500);

    [Menu("Operate tree: press Apply when done", "Off: leaves the pending changes for you to review and Apply yourself")]
    public ToggleNode OperateTreeAutoApply { get; set; } = new ToggleNode(false);

    public ToggleNode Enable { get; set; } = new ToggleNode(false);
}
