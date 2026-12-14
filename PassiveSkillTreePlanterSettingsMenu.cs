using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using ExileCore2;
using ExileCore2.Shared.Helpers;
using Hexa.NET.ImGui;
using PassiveSkillTreePlanter.UrlDecoders;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;

namespace PassiveSkillTreePlanter;

internal sealed class PassiveSkillTreePlanterSettingsMenu
{
    private const string TreeRowDragPayloadId = "PstpBuildEditTreeIndex";

    private readonly PassiveSkillTreePlanter _plugin;
    private string _addNewBuildFile = "";
    private string _treeDataVersion;
    private bool _showAtlasBuildNotes = true;
    private bool _showCharacterBuildNotes = true;

    public PassiveSkillTreePlanterSettingsMenu(PassiveSkillTreePlanter plugin)
    {
        _plugin = plugin;
    }

    private PassiveSkillTreePlanterSettings Settings => _plugin.Settings;

    private static void CenterCellContentHorizontally(float itemWidth)
    {
        var available = ImGui.GetContentRegionAvail().X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (available - itemWidth) * 0.5f));
    }

    private static bool FullCellCenteredButton(string labelId)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight());
        ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(0.5f, 0.5f));
        var result = ImGui.Button(labelId, size);
        ImGui.PopStyleVar();
        return result;
    }

    private static void DrawTypeCell(ESkillTreeType type)
    {
        var (text, color) = type switch
        {
            ESkillTreeType.Character => ("Char", Color.LightGreen),
            ESkillTreeType.Atlas => ("Atlas", Color.LightSkyBlue),
            _ => ("?", Color.OrangeRed),
        };
        CenterCellContentHorizontally(ImGui.CalcTextSize(text).X);
        ImGui.TextColored(color.ToImguiVec4(), text);
        if (type == ESkillTreeType.Unknown && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Can't decode this tree link");
        }
    }

    public void Draw(Action drawCorePluginSettings)
    {
        _plugin.ProcessPendingTreeData();
        var contentRegionAvail = ImGui.GetContentRegionAvail();
        if (!ImGui.BeginTabBar("PassiveSkillTreePlanter_MainTabs"))
        {
            return;
        }

        if (ImGui.BeginTabItem("Passive Tree"))
        {
            DrawBuildSelectionSharedMenu(ESkillTreeType.Character);
            DrawTreeLoadTableSection(_plugin.SelectedBuildData.Trees.Where(t => t.Type == ESkillTreeType.Character).ToList(), "CharLoad");
            DrawBuildNotesSubsection(_plugin.SelectedBuildData.Notes, ref _showCharacterBuildNotes, "CharSelNotes");
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Atlas Tree"))
        {
            DrawBuildSelectionSharedMenu(ESkillTreeType.Atlas);
            DrawTreeLoadTableSection(_plugin.AtlasBuildData.Trees.Where(t => t.Type == ESkillTreeType.Atlas).ToList(), "AtlasLoad");
            DrawBuildNotesSubsection(_plugin.AtlasBuildData.Notes, ref _showAtlasBuildNotes, "AtlasSelNotes");
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Build Edit"))
        {
            DrawBuildEdit(contentRegionAvail);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Tree data"))
        {
            DrawTreeDataTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Campaign bonuses"))
        {
            DrawCampaignBonusesTab();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Settings"))
        {
            drawCorePluginSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawTreeDataTab()
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted("The passive tree layout comes from Path of Building (PoE2)'s tree data (tree.json, or tree.lua from 1_0 on). " +
                              "It is used for the connection lines, node names and the path editor; rings are drawn on the in-game nodes directly. " +
                              "The atlas tree has no public data export, so it only gets rings (no lines).");
        ImGui.Spacing();
        var data = _plugin.SkillTreeData;
        ImGui.TextColored((data.IsLoaded ? Color.LightGreen : Color.OrangeRed).ToImguiVec4(), _plugin.TreeDataStatus);
        ImGui.PopTextWrapPos();
        ImGui.Separator();

        _treeDataVersion ??= Settings.TreeDataVersion;
        ImGui.SetNextItemWidth(100);
        if (ImGui.InputText("PoB tree version (e.g. 1_0)", ref _treeDataVersion, 16))
        {
            Settings.TreeDataVersion = _treeDataVersion.Trim();
        }

        ImGui.BeginDisabled(_plugin.TreeDataDownloadBusy || string.IsNullOrWhiteSpace(_treeDataVersion));
        if (ImGui.Button($"Download tree data {_treeDataVersion} from PoB2 GitHub"))
        {
            _plugin.DownloadPobTreeData(_treeDataVersion);
        }

        var localPob = PassiveSkillTreePlanter.FindLocalPobTreeData(_treeDataVersion);
        ImGui.BeginDisabled(localPob == null);
        if (ImGui.Button("Import from local Path of Building (PoE2) install"))
        {
            _plugin.ImportTreeDataFile(localPob);
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(localPob ?? "No PoB2 install found in %APPDATA%\\Path of Building Community (PoE2)");
        }

        ImGui.BeginDisabled(!File.Exists(_plugin.UserTreeDataPath));
        if (ImGui.Button("Revert to the tree data bundled with the plugin"))
        {
            _plugin.UseBundledTreeData();
        }

        ImGui.EndDisabled();
        ImGui.EndDisabled();

        if (ImGui.Button("Open PathOfBuilding-PoE2 TreeData on GitHub"))
        {
            Process.Start(new ProcessStartInfo("https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/tree/dev/src/TreeData") { UseShellExecute = true });
        }
    }

    private void DrawCampaignBonusesTab()
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted("Permanent campaign rewards (e.g. Fire Tattoo of Ngamahu: +5 Strength or +5% Fire Resistance) are listed " +
                              "with your allocated passives. With this on they are left out of the overlay, the wrong node count, " +
                              "Operate tree and \"Export current character tree\". Nodes that are part of the loaded tree are never filtered.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();

        var ignore = Settings.IgnoreCampaignBonuses.Value;
        if (ImGui.Checkbox("Ignore campaign bonuses", ref ignore))
        {
            Settings.IgnoreCampaignBonuses.Value = ignore;
        }

        var patterns = Settings.CampaignBonusNamePatterns ?? "";
        if (ImGui.InputText("Name patterns", ref patterns, 1024))
        {
            Settings.CampaignBonusNamePatterns = patterns;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Comma separated, case-insensitive. Allocated passives whose in-game name contains one of these count as campaign bonuses.\n" +
                             "Passives that aren't on the passive tree (missing from tree.json) always count as bonuses.");
        }

        ImGui.Separator();
        List<(ushort Id, string Name, string Reason)> bonuses;
        try
        {
            bonuses = _plugin.GetCurrentCharacterNodes()
                .Select(id => (id, name: _plugin.GetGamePassiveName(id), reason: _plugin.GetCampaignBonusReason(id)))
                .Where(x => x.reason != null)
                .OrderBy(x => x.name)
                .ToList();
        }
        catch (Exception ex)
        {
            ImGui.TextDisabled($"Can't read your allocated passives: {ex.Message}");
            return;
        }

        if (bonuses.Count == 0)
        {
            ImGui.TextDisabled("No campaign bonuses detected among your allocated passives.");
            return;
        }

        ImGui.Text($"Detected on this character ({bonuses.Count}):");
        if (ImGui.BeginTable("CampaignBonuses", 3, TableFlags))
        {
            ImGui.TableSetupColumn("Id", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Why", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            foreach (var (id, name, reason) in bonuses)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.Text(id.ToString());
                ImGui.TableSetColumnIndex(1);
                ImGui.TextUnformatted(string.IsNullOrEmpty(name) ? "(unknown)" : name);
                ImGui.TableSetColumnIndex(2);
                ImGui.TextUnformatted(reason);
            }

            ImGui.EndTable();
        }

        if (_plugin.SkillTreeData.IsLoaded && bonuses.Any(b => b.Reason.StartsWith("not on")))
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextDisabled("If a real tree node shows up here, the tree data is older than the game; update it in the Tree data tab.");
            ImGui.PopTextWrapPos();
        }
    }

    private void OpenBuildFolder()
    {
        Process.Start("explorer.exe", _plugin.SkillTreeUrlFilesDir);
    }

    private void DrawBuildSelectionSharedMenu(ESkillTreeType sectionTreeKind)
    {
        if (ImGui.Button("Open Build Folder"))
        {
            OpenBuildFolder();
        }

        ImGui.SameLine();
        if (ImGui.Button("(Re)Load List"))
        {
            _plugin.ReloadBuildList();
        }

        ImGui.Separator();
        switch (sectionTreeKind)
        {
            case ESkillTreeType.Character:
            {
                var buildName = ImGuiExtension.ComboBox("Character build", Settings.SelectedBuild, _plugin.BuildFiles, out var didChange, ImGuiComboFlags.HeightLarge);
                if (didChange)
                {
                    _plugin.LoadBuild(buildName);
                }

                break;
            }
            case ESkillTreeType.Atlas:
            {
                var buildName = ImGuiExtension.ComboBox("Atlas build", Settings.SelectedAtlasBuild, _plugin.BuildFiles, out var didChange, ImGuiComboFlags.HeightLarge);
                if (didChange)
                {
                    _plugin.LoadAtlasBuild(buildName);
                }

                break;
            }
        }

        var buildLink = sectionTreeKind switch
        {
            ESkillTreeType.Character => _plugin.SelectedBuildData.BuildLink,
            ESkillTreeType.Atlas => _plugin.AtlasBuildData.BuildLink,
            _ => "",
        };
        ImGui.BeginDisabled(string.IsNullOrEmpty(buildLink));
        if (ImGui.Button($"Open build guide##forumBtn_{sectionTreeKind}"))
        {
            Process.Start(new ProcessStartInfo(buildLink) { UseShellExecute = true });
        }

        ImGui.EndDisabled();

        ImGuiHelpers.InputTextClamped("##CreationLabel", ref _addNewBuildFile, 1024, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.BeginDisabled(!_plugin.CanRename(_addNewBuildFile));
        if (ImGui.Button($"Add new build {_addNewBuildFile}"))
        {
            TreeConfig.SaveSettingFile(Path.Join(_plugin.SkillTreeUrlFilesDir, _addNewBuildFile), new TreeConfig.SkillTreeData());
            _addNewBuildFile = string.Empty;
            _plugin.ReloadBuildList();
        }

        ImGui.EndDisabled();
    }

    private static void DrawBuildNotesSubsection(string notesText, ref bool showNotes, string subsectionId)
    {
        ImGui.Spacing();
        ImGui.Checkbox($"Show notes##{subsectionId}", ref showNotes);
        ImGui.Separator();
        if (showNotes)
        {
            ImGui.BeginChild($"#notes{subsectionId}");
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(notesText ?? "");
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
        }
    }

    private const ImGuiTableFlags TableFlags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.Resizable;

    private void DrawTreeLoadTableSection(List<TreeConfig.Tree> trees, string idPrefix)
    {
        if (!ImGui.BeginTable($"LoadTable_{idPrefix}", 3, TableFlags))
        {
            return;
        }

        ImGui.TableSetupColumn("Load", ImGuiTableColumnFlags.WidthFixed, 56);
        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 42);
        ImGui.TableSetupColumn("Tree Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();
        for (var i = 0; i < trees.Count; i++)
        {
            ImGui.TableNextRow();
            ImGui.PushID($"{idPrefix}_row_{i}");
            ImGui.TableSetColumnIndex(0);
            if (FullCellCenteredButton("LOAD"))
            {
                _plugin.LoadUrl(trees[i].SkillTreeUrl);
            }

            ImGui.TableSetColumnIndex(1);
            DrawTypeCell(trees[i].Type);
            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted(string.IsNullOrEmpty(trees[i].Tag) ? " " : $" {trees[i].Tag}");
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawBuildEdit(Vector2 contentRegionArea)
    {
        if (ImGui.Button("Open Build Folder"))
        {
            OpenBuildFolder();
        }

        ImGui.SameLine();
        if (ImGui.Button("(Re)Load List"))
        {
            _plugin.ReloadBuildList();
        }

        ImGui.Separator();
        var buildName = ImGuiExtension.ComboBox("Build to edit", Settings.SelectedEditBuild, _plugin.BuildFiles, out var didChange, ImGuiComboFlags.HeightLarge);
        if (didChange)
        {
            _plugin.LoadEditBuild(buildName);
        }

        var buildNameEditorValue = _plugin.BuildNameEditorValue;
        ImGuiHelpers.InputTextClamped("##RenameLabel", ref buildNameEditorValue, 200, ImGuiInputTextFlags.None);
        _plugin.BuildNameEditorValue = buildNameEditorValue;
        ImGui.SameLine();
        ImGui.BeginDisabled(!_plugin.CanRename(_plugin.BuildNameEditorValue));
        if (ImGui.Button("Rename Build"))
        {
            _plugin.RenameFile(_plugin.BuildNameEditorValue, Settings.SelectedEditBuild);
        }

        ImGui.EndDisabled();

        ImGui.BeginDisabled(string.IsNullOrWhiteSpace(Settings.SelectedEditBuild));
        if (ImGui.Button("Save Build") || (_plugin.EditBuildData.Modified && Settings.SaveChangesAutomatically && !string.IsNullOrWhiteSpace(Settings.SelectedEditBuild)))
        {
            _plugin.SaveEditBuild();
        }

        ImGui.EndDisabled();
        if (_plugin.EditBuildData.Modified)
        {
            ImGui.TextColored(Color.Red.ToImguiVec4(), "Unsaved changes detected");
        }

        ImGui.Separator();
        var trees = _plugin.EditBuildData.Trees;
        var buildLink = _plugin.EditBuildData.BuildLink ?? "";
        if (ImGuiHelpers.InputTextClamped("Build guide link", ref buildLink, 1024, ImGuiInputTextFlags.None))
        {
            _plugin.EditBuildData.BuildLink = buildLink.Replace("\0", null);
            _plugin.EditBuildData.Modified = true;
        }

        ImGui.Text("Notes");
        var notes = _plugin.EditBuildData.Notes ?? "";
        if (ImGuiHelpers.InputTextMultilineClamped("##Notes", ref notes, 150000, new Vector2(contentRegionArea.X - 20, 200)))
        {
            _plugin.EditBuildData.Notes = notes.Replace("\0", null);
            _plugin.EditBuildData.Modified = true;
        }

        ImGui.Separator();
        if (trees.Count > 0)
        {
            if (ImGui.BeginTable("EditTreesTable", 5, TableFlags))
            {
                ImGui.TableSetupColumn("Drag", ImGuiTableColumnFlags.WidthFixed, 40);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 38);
                ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 42);
                ImGui.TableSetupColumn("Tree Name", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Skill Tree (link or node list)", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();
                for (var i = 0; i < trees.Count; i++)
                {
                    ImGui.TableNextRow();
                    ImGui.PushID(i);
                    var removed = DrawTreeEdit(trees, i);
                    ImGui.PopID();
                    if (removed)
                    {
                        break;
                    }
                }

                ImGui.EndTable();
            }

            ImGui.Separator();
        }
        else
        {
            ImGui.TextDisabled("No trees in this build yet");
        }

        if (ImGui.Button("+##AN"))
        {
            trees.Add(new TreeConfig.Tree());
            _plugin.EditBuildData.Modified = true;
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Add an empty row. Paste a PoB2 tree link or a comma separated node id list (prefix with atlas: for the atlas tree).");
        }

        ImGui.SameLine();
        if (ImGui.Button("Export current character tree"))
        {
            trees.Add(new TreeConfig.Tree
            {
                Tag = "Current character tree",
                SkillTreeUrl = PathOfExileUrlDecoder.Encode(_plugin.GetCurrentCharacterNodesForExport(), ESkillTreeType.Character),
            });
            _plugin.EditBuildData.Modified = true;
        }

        ImGui.SameLine();
        if (ImGui.Button("Export current atlas tree"))
        {
            trees.Add(new TreeConfig.Tree
            {
                Tag = "Current atlas tree",
                SkillTreeUrl = PathOfExileUrlDecoder.Encode(_plugin.GetCurrentAtlasNodes(), ESkillTreeType.Atlas),
            });
            _plugin.EditBuildData.Modified = true;
        }

        foreach (var importer in _plugin.UrlImporters)
        {
            ImGui.PushID(importer.GetHashCode());
            var tree = importer.DrawAddInterface();
            ImGui.PopID();
            if (tree != null)
            {
                trees.Add(tree);
                _plugin.EditBuildData.Modified = true;
            }
        }
    }

    /// <returns>true if the row was removed</returns>
    private bool DrawTreeEdit(List<TreeConfig.Tree> trees, int treeIndex)
    {
        ImGui.TableSetColumnIndex(0);
        var tree = trees[treeIndex];
        var cursor = ImGui.GetCursorScreenPos();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.Button("=", new Vector2(30, 20));
        ImGui.PopStyleColor();
        if (ImGui.BeginDragDropSource())
        {
            ImGuiHelpers.SetDragDropPayload(TreeRowDragPayloadId, treeIndex);
            ImGui.TextUnformatted(string.IsNullOrEmpty(tree.Tag) ? $"(tree {treeIndex})" : tree.Tag);
            ImGui.EndDragDropSource();
        }
        else if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Drag to reorder");
        }

        ImGui.SetCursorScreenPos(cursor);
        ImGui.InvisibleButton($"dropTreeRow##{treeIndex}", new Vector2(30, 20));
        if (ImGui.BeginDragDropTarget())
        {
            var source = ImGuiHelpers.AcceptDragDropPayload<int>(TreeRowDragPayloadId);
            if (source is { } sourceIndex && sourceIndex >= 0 && sourceIndex < trees.Count && sourceIndex != treeIndex)
            {
                var item = trees[sourceIndex];
                trees.RemoveAt(sourceIndex);
                trees.Insert(treeIndex, item);
                _plugin.EditBuildData.Modified = true;
            }

            ImGui.EndDragDropTarget();
        }

        ImGui.TableSetColumnIndex(1);
        if (FullCellCenteredButton("X##REMOVERULE"))
        {
            trees.RemoveAt(treeIndex);
            _plugin.EditBuildData.Modified = true;
            return true;
        }

        ImGui.TableSetColumnIndex(2);
        DrawTypeCell(tree.Type);

        ImGui.TableSetColumnIndex(3);
        ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGuiHelpers.InputTextClamped("##TAG", ref tree.Tag, 1024, ImGuiInputTextFlags.None))
        {
            _plugin.EditBuildData.Modified = true;
        }

        ImGui.PopItemWidth();

        ImGui.TableSetColumnIndex(4);
        ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGuiHelpers.InputTextClamped("##GN", ref tree.SkillTreeUrl, 4096, ImGuiInputTextFlags.None))
        {
            tree.ResetType();
            _plugin.EditBuildData.Modified = true;
        }

        ImGui.PopItemWidth();
        return false;
    }
}
