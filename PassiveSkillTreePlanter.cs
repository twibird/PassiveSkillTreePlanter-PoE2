using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExileCore2;
using ExileCore2.PoEMemory.Elements;
using ExileCore2.Shared;
using Hexa.NET.ImGui;
using PassiveSkillTreePlanter.SkillTree;
using PassiveSkillTreePlanter.TreeGraph;
using PassiveSkillTreePlanter.UrlDecoders;
using PassiveSkillTreePlanter.UrlImporters;
using Color = System.Drawing.Color;
using Vector2 = System.Numerics.Vector2;

namespace PassiveSkillTreePlanter;

public class PassiveSkillTreePlanter : BaseSettingsPlugin<PassiveSkillTreePlanterSettings>
{
    private enum ConnectionType
    {
        Deallocate,
        Allocate,
        Allocated
    }

    private sealed class PanelElementCache
    {
        public long PanelAddress;
        public bool WasVisible;
        public DateTime RefreshedAt;
        public Dictionary<ushort, TreePassiveElement> ById = new();
        public List<ushort> FitSample = new();
    }

    private const string SkillTreeDataFile = "SkillTreeData.json";
    private const string PobTreeDataUrlFormat = "https://raw.githubusercontent.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/dev/src/TreeData/{0}/{1}";

    // PoB2 stopped shipping tree.json with 1_0; tree.lua has the same data
    private static readonly string[] PobTreeDataFiles = ["tree.json", "tree.lua"];
    private const string SkillTreeDir = "Builds";
    private static readonly TimeSpan ElementCacheLifetime = TimeSpan.FromSeconds(10);

    private readonly List<BaseUrlImporter> _importers = [new PobbinTreeImporter(), new PobCodeImporter()];
    private readonly Dictionary<ushort, bool> _nodeMap = new();
    private readonly PanelElementCache _characterPanelCache = new();
    private readonly PanelElementCache _atlasPanelCache = new();
    private PoeTreeData _skillTreeData = new();
    private volatile PoeTreeData _pendingTreeData;
    private HashSet<ushort> _atlasUrlNodeIds = new();
    private HashSet<ushort> _characterUrlNodeIds = new();
    private SyncTask<bool> _currentTask;
    private bool _editorShown;
    private int _treeDataDownloadBusy;
    private Task<HashSet<ushort>> _pathingNodes;
    private PassiveSkillTreePlanterSettingsMenu _settingsMenu;

    internal string BuildNameEditorValue = "";
    internal string TreeDataStatus { get; private set; } = "";
    internal bool TreeDataDownloadBusy => Volatile.Read(ref _treeDataDownloadBusy) != 0;
    internal PoeTreeData SkillTreeData => _skillTreeData;
    internal List<string> BuildFiles { get; private set; } = new();
    internal TreeConfig.SkillTreeData SelectedBuildData { get; private set; } = new();
    internal TreeConfig.SkillTreeData AtlasBuildData { get; private set; } = new();
    internal TreeConfig.SkillTreeData EditBuildData { get; private set; } = new();
    internal IReadOnlyList<BaseUrlImporter> UrlImporters => _importers;

    public string SkillTreeUrlFilesDir => Directory.CreateDirectory(Path.Join(ConfigDirectory, SkillTreeDir)).FullName;

    /// <summary>Tree data downloaded or imported by the user; takes priority over the copy shipped with the plugin</summary>
    internal string UserTreeDataPath => Path.Join(ConfigDirectory, SkillTreeDataFile);

    private string BundledTreeDataPath => Path.Join(DirectoryFullName, "data", SkillTreeDataFile);

    public PassiveSkillTreePlanter()
    {
        Name = "Passive Skill Tree Planner";
    }

    public override bool Initialise()
    {
        return true;
    }

    public override void OnLoad()
    {
        _settingsMenu = new PassiveSkillTreePlanterSettingsMenu(this);
        ReloadGameTreeData();
        ReloadBuildList();
        if (string.IsNullOrWhiteSpace(Settings.SelectedBuild))
        {
            Settings.SelectedBuild = "default";
        }

        LoadBuild(Settings.SelectedBuild);
        if (string.IsNullOrWhiteSpace(Settings.SelectedAtlasBuild))
        {
            Settings.SelectedAtlasBuild = Settings.SelectedBuild;
        }

        LoadAtlasBuild(Settings.SelectedAtlasBuild);
        if (string.IsNullOrWhiteSpace(Settings.SelectedEditBuild))
        {
            Settings.SelectedEditBuild = Settings.SelectedBuild;
        }

        LoadEditBuild(Settings.SelectedEditBuild);
        LoadUrl(Settings.LastSelectedAtlasUrl);
        LoadUrl(Settings.LastSelectedCharacterUrl);
    }

    #region Builds

    internal void ReloadBuildList()
    {
        BuildFiles = TreeConfig.GetBuilds(SkillTreeUrlFilesDir);
    }

    internal void LoadBuild(string buildName)
    {
        Settings.SelectedBuild = buildName;
        SelectedBuildData = TreeConfig.LoadBuild(SkillTreeUrlFilesDir, Settings.SelectedBuild) ?? new TreeConfig.SkillTreeData();
        _characterUrlNodeIds = new HashSet<ushort>();
        SyncAtlasBuildDataIfSameFile();
    }

    internal void LoadEditBuild(string buildName)
    {
        if (BuildFiles.Count == 0)
        {
            ReloadBuildList();
        }

        if (BuildFiles.Count > 0 && (string.IsNullOrWhiteSpace(buildName) || !BuildFiles.Contains(buildName)))
        {
            buildName = BuildFiles.Contains(Settings.SelectedBuild) ? Settings.SelectedBuild : BuildFiles[0];
        }

        Settings.SelectedEditBuild = buildName ?? string.Empty;
        EditBuildData = string.IsNullOrWhiteSpace(buildName)
            ? new TreeConfig.SkillTreeData()
            : TreeConfig.LoadBuild(SkillTreeUrlFilesDir, buildName) ?? new TreeConfig.SkillTreeData();
        BuildNameEditorValue = Settings.SelectedEditBuild;
    }

    internal void LoadAtlasBuild(string buildName)
    {
        Settings.SelectedAtlasBuild = buildName;
        AtlasBuildData = string.Equals(Settings.SelectedAtlasBuild, Settings.SelectedBuild, StringComparison.Ordinal)
            ? SelectedBuildData
            : TreeConfig.LoadBuild(SkillTreeUrlFilesDir, Settings.SelectedAtlasBuild) ?? new TreeConfig.SkillTreeData();
        _atlasUrlNodeIds = new HashSet<ushort>();
    }

    private void SyncAtlasBuildDataIfSameFile()
    {
        if (string.Equals(Settings.SelectedAtlasBuild, Settings.SelectedBuild, StringComparison.Ordinal))
        {
            AtlasBuildData = SelectedBuildData;
        }
    }

    internal void SaveEditBuild()
    {
        EditBuildData.Modified = false;
        TreeConfig.SaveSettingFile(Path.Join(SkillTreeUrlFilesDir, Settings.SelectedEditBuild), EditBuildData);
        ReloadBuildList();
        if (string.Equals(Settings.SelectedEditBuild, Settings.SelectedBuild, StringComparison.Ordinal))
        {
            LoadBuild(Settings.SelectedBuild);
        }

        if (string.Equals(Settings.SelectedEditBuild, Settings.SelectedAtlasBuild, StringComparison.Ordinal))
        {
            LoadAtlasBuild(Settings.SelectedAtlasBuild);
        }
    }

    internal void LoadUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var (nodes, type) = TreeEncoder.DecodeUrl(url.Trim());
        if (nodes == null)
        {
            LogMessage($"PassiveSkillTree: Can't decode url {url}", 10);
            return;
        }

        switch (type)
        {
            case ESkillTreeType.Character:
                _characterUrlNodeIds = nodes;
                Settings.LastSelectedCharacterUrl = url;
                ValidateNodes(_characterUrlNodeIds, _skillTreeData);
                break;
            case ESkillTreeType.Atlas:
                _atlasUrlNodeIds = nodes;
                Settings.LastSelectedAtlasUrl = url;
                break;
        }
    }

    private static string CleanFileName(string fileName)
    {
        return Path.GetInvalidFileNameChars().Aggregate(fileName, (current, c) => current.Replace(c.ToString(), string.Empty));
    }

    internal void RenameFile(string fileName, string oldFileName)
    {
        fileName = CleanFileName(fileName);
        File.Move(Path.Combine(SkillTreeUrlFilesDir, oldFileName + ".json"), Path.Combine(SkillTreeUrlFilesDir, fileName + ".json"));
        if (string.Equals(Settings.SelectedAtlasBuild, oldFileName, StringComparison.Ordinal))
        {
            Settings.SelectedAtlasBuild = fileName;
        }

        if (string.Equals(Settings.SelectedBuild, oldFileName, StringComparison.Ordinal))
        {
            Settings.SelectedBuild = fileName;
        }

        if (string.Equals(Settings.SelectedEditBuild, oldFileName, StringComparison.Ordinal))
        {
            Settings.SelectedEditBuild = fileName;
        }

        ReloadBuildList();
        LoadBuild(Settings.SelectedBuild);
        LoadAtlasBuild(Settings.SelectedAtlasBuild);
        LoadEditBuild(Settings.SelectedEditBuild);
    }

    internal bool CanRename(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Intersect(Path.GetInvalidFileNameChars()).Any())
        {
            return false;
        }

        return !File.Exists(Path.Combine(SkillTreeUrlFilesDir, fileName + ".json"));
    }

    private void ValidateNodes(HashSet<ushort> currentNodes, PoeTreeData treeData)
    {
        if (treeData is not { IsLoaded: true })
        {
            return;
        }

        var missing = currentNodes.Where(x => !treeData.SkillNodes.ContainsKey(x)).ToList();
        if (missing.Any())
        {
            LogError($"Can't find passive skill tree nodes with ids: {string.Join(", ", missing)}. The tree data might be outdated (see the Tree data tab).", 5);
        }
    }

    internal HashSet<ushort> GetCurrentCharacterNodes() => GameController.Game.IngameState.ServerData.PassiveSkillIds.ToHashSet();
    internal HashSet<ushort> GetCurrentAtlasNodes() => GameController.Game.IngameState.ServerData.AtlasPassiveSkillIds.ToHashSet();

    /// <summary>Current character tree without campaign bonuses, for saving into a build</summary>
    internal HashSet<ushort> GetCurrentCharacterNodesForExport()
    {
        var nodes = GetCurrentCharacterNodes();
        RemoveCampaignBonuses(nodes, new HashSet<ushort>());
        return nodes;
    }

    #endregion

    #region Campaign bonuses

    private readonly Dictionary<ushort, string> _gamePassiveNames = new();
    private string _bonusPatternSource;
    private string[] _bonusPatterns = [];

    internal string GetGamePassiveName(ushort id)
    {
        if (_gamePassiveNames.TryGetValue(id, out var name))
        {
            return name;
        }

        try
        {
            name = GameController.Files.PassiveSkills.GetPassiveSkillByPassiveId(id)?.Name;
        }
        catch
        {
            name = null;
        }

        // don't cache misses: the files may not be loaded yet
        if (!string.IsNullOrEmpty(name))
        {
            _gamePassiveNames[id] = name;
        }

        return name ?? "";
    }

    private string[] BonusNamePatterns
    {
        get
        {
            if (!ReferenceEquals(_bonusPatternSource, Settings.CampaignBonusNamePatterns))
            {
                _bonusPatternSource = Settings.CampaignBonusNamePatterns;
                _bonusPatterns = (_bonusPatternSource ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }

            return _bonusPatterns;
        }
    }

    /// <summary>
    /// Why an allocated passive counts as a campaign bonus (quest rewards such as the Tattoos of the Ancestors),
    /// or null if it's a regular tree node. Bonuses aren't nodes of the passive graph, so they're missing from tree.json;
    /// the name patterns are a fallback in case a bonus ever shows up in the tree data.
    /// </summary>
    internal string GetCampaignBonusReason(ushort id)
    {
        if (_skillTreeData is { IsLoaded: true } && !_skillTreeData.SkillNodes.ContainsKey(id))
        {
            return "not on the passive tree";
        }

        var patterns = BonusNamePatterns;
        if (patterns.Length > 0)
        {
            var name = GetGamePassiveName(id);
            var pattern = patterns.FirstOrDefault(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
            if (pattern != null)
            {
                return $"name contains \"{pattern}\"";
            }
        }

        return null;
    }

    /// <summary>Removes campaign bonuses from the allocated set. Nodes that are part of the plan are always kept.</summary>
    /// <returns>number of nodes removed</returns>
    internal int RemoveCampaignBonuses(HashSet<ushort> allocatedNodeIds, IReadOnlySet<ushort> targetNodeIds)
    {
        if (!Settings.IgnoreCampaignBonuses)
        {
            return 0;
        }

        return allocatedNodeIds.RemoveWhere(id => !targetNodeIds.Contains(id) && GetCampaignBonusReason(id) != null);
    }

    public override void AreaChange(AreaInstance area)
    {
        _gamePassiveNames.Clear();
    }

    #endregion

    #region Tree data

    private void ReloadGameTreeData()
    {
        var path = File.Exists(UserTreeDataPath) ? UserTreeDataPath : BundledTreeDataPath;
        if (!File.Exists(path))
        {
            TreeDataStatus = $"No tree data found (looked for {UserTreeDataPath} and {BundledTreeDataPath})";
            LogMessage($"Passive skill tree: {TreeDataStatus}", 10);
            return;
        }

        try
        {
            _skillTreeData = PoeTreeData.Decode(File.ReadAllText(path), path);
            TreeDataStatus = $"Loaded {_skillTreeData.SkillNodes.Count} nodes from {path}";
        }
        catch (Exception ex)
        {
            TreeDataStatus = $"Failed to load {path}: {ex.Message}";
            LogError($"Passive skill tree: {TreeDataStatus}", 10);
        }
    }

    internal void ProcessPendingTreeData()
    {
        if (_pendingTreeData is { } data)
        {
            _pendingTreeData = null;
            _skillTreeData = data;
            _characterPanelCache.PanelAddress = 0;
            TreeDataStatus = $"Loaded {data.SkillNodes.Count} nodes from {data.Source}";
            ValidateNodes(_characterUrlNodeIds, data);
        }
    }

    internal static string FindLocalPobTreeData(string preferredVersion)
    {
        var root = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Path of Building Community (PoE2)", "TreeData");
        if (!Directory.Exists(root))
        {
            return null;
        }

        string FindIn(string dir) => PobTreeDataFiles.Select(f => Path.Join(dir, f)).FirstOrDefault(File.Exists);

        if (!string.IsNullOrWhiteSpace(preferredVersion) && FindIn(Path.Join(root, preferredVersion.Trim())) is { } preferred)
        {
            return preferred;
        }

        return Directory.GetDirectories(root)
            .Select(dir => (dir, match: Regex.Match(Path.GetFileName(dir), @"^(\d+)_(\d+)$")))
            .Where(x => x.match.Success)
            .OrderByDescending(x => int.Parse(x.match.Groups[1].Value))
            .ThenByDescending(x => int.Parse(x.match.Groups[2].Value))
            .Select(x => FindIn(x.dir))
            .FirstOrDefault(x => x != null);
    }

    internal void QueueTreeDataUpdate(Func<CancellationToken, Task<string>> jsonSource, string description)
    {
        if (Interlocked.CompareExchange(ref _treeDataDownloadBusy, 1, 0) != 0)
        {
            return;
        }

        TreeDataStatus = $"{description}...";
        Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var json = await jsonSource(cts.Token).ConfigureAwait(false);
                if (LuaTableReader.LooksLikeLua(json))
                {
                    json = LuaTableReader.Parse(json).ToString(Newtonsoft.Json.Formatting.None);
                }

                var decoded = PoeTreeData.Decode(json, UserTreeDataPath);
                if (decoded.SkillNodes.Count == 0)
                {
                    throw new InvalidOperationException("JSON did not decode to any skill nodes.");
                }

                await File.WriteAllTextAsync(UserTreeDataPath, json, cts.Token).ConfigureAwait(false);
                _pendingTreeData = decoded;
            }
            catch (Exception ex)
            {
                TreeDataStatus = $"{description} failed: {ex.Message}";
                LogError($"Passive skill tree: {TreeDataStatus}", 10);
            }
            finally
            {
                Interlocked.Exchange(ref _treeDataDownloadBusy, 0);
            }
        });
    }

    internal void DownloadPobTreeData(string version)
    {
        version = version.Trim();
        QueueTreeDataUpdate(async token =>
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "PassiveSkillTreePlanter (ExileCore2 plugin)");
            foreach (var file in PobTreeDataFiles)
            {
                using var response = await http.GetAsync(string.Format(PobTreeDataUrlFormat, version, file), token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }

            throw new FileNotFoundException($"PoB2 has no tree data for version {version} ({string.Join(" or ", PobTreeDataFiles)})");
        }, $"Downloading PoB2 tree data {version}");
    }

    internal void ImportTreeDataFile(string path)
    {
        QueueTreeDataUpdate(token => File.ReadAllTextAsync(path, token), $"Importing {path}");
    }

    internal void UseBundledTreeData()
    {
        try
        {
            if (File.Exists(UserTreeDataPath))
            {
                File.Delete(UserTreeDataPath);
            }
        }
        catch (Exception ex)
        {
            LogError($"Can't delete {UserTreeDataPath}: {ex.Message}", 10);
        }

        ReloadGameTreeData();
        _characterPanelCache.PanelAddress = 0;
    }

    #endregion

    #region Rendering

    public override void DrawSettings()
    {
        _settingsMenu ??= new PassiveSkillTreePlanterSettingsMenu(this);
        _settingsMenu.Draw(() => base.DrawSettings());
    }

    public override void Render()
    {
        ProcessPendingTreeData();
        var ingameUi = GameController.Game.IngameState.IngameUi;
        DrawTreeOverlay(ingameUi.TreePanel, _characterPanelCache, _skillTreeData, _characterUrlNodeIds, GetCurrentCharacterNodes, ESkillTreeType.Character);
        DrawTreeOverlay(ingameUi.AtlasTreePanel, _atlasPanelCache, null, _atlasUrlNodeIds, GetCurrentAtlasNodes, ESkillTreeType.Atlas);
        TaskUtils.RunOrRestart(ref _currentTask, () => null);
    }

    private void RefreshElementCache(TreePanel panel, PanelElementCache cache, PoeTreeData treeData)
    {
        cache.PanelAddress = panel.Address;
        cache.RefreshedAt = DateTime.Now;
        try
        {
            cache.ById = panel.Passives
                .Where(x => x?.PassiveSkill != null)
                .Select(x => (element: x, id: x.PassiveSkill.PassiveId))
                .Where(x => x.id is > 0 and <= ushort.MaxValue)
                .DistinctBy(x => x.id)
                .ToDictionary(x => (ushort)x.id, x => x.element);
        }
        catch (Exception ex)
        {
            cache.ById = new Dictionary<ushort, TreePassiveElement>();
            DebugWindow.LogError($"PassiveSkillTreePlanter: failed to read tree passives: {ex.Message}");
        }

        // spread-out sample of main tree nodes used to fit tree.json coordinates to the screen
        var candidates = treeData is { IsLoaded: true }
            ? cache.ById.Keys.Where(id => treeData.SkillNodes.TryGetValue(id, out var n) && n.AscendancyName == null && !n.IsIgnored && n.Group != null)
                .OrderBy(id => id)
                .ToList()
            : new List<ushort>();
        var step = Math.Max(1, candidates.Count / 48);
        cache.FitSample = candidates.Where((_, i) => i % step == 0).Take(48).ToList();
    }

    private void DrawTreeOverlay(TreePanel treePanel, PanelElementCache cache, PoeTreeData treeData, IReadOnlySet<ushort> targetNodeIds,
        Func<HashSet<ushort>> allocatedNodeIdsFunc, ESkillTreeType type)
    {
        if (treePanel == null || treePanel.Address == 0 || !treePanel.IsVisible)
        {
            cache.WasVisible = false;
            return;
        }

        if (!cache.WasVisible || cache.PanelAddress != treePanel.Address ||
            DateTime.Now - cache.RefreshedAt > (cache.ById.Count == 0 ? TimeSpan.FromSeconds(1) : ElementCacheLifetime))
        {
            RefreshElementCache(treePanel, cache, treeData);
        }

        cache.WasVisible = true;
        var allocatedNodeIds = allocatedNodeIdsFunc();
        if (treeData is { IsLoaded: true })
        {
            // class start nodes are never part of a planned tree
            allocatedNodeIds.RemoveWhere(id => treeData.SkillNodes.TryGetValue(id, out var n) && n.IsIgnored);
        }

        var ignoredBonuses = type == ESkillTreeType.Character ? RemoveCampaignBonuses(allocatedNodeIds, targetNodeIds ?? new HashSet<ushort>()) : 0;

        var projector = new TreeProjector(cache.ById, treeData, cache.FitSample) { RingScale = Settings.RingScale.Value };
        if (_editorShown && type == ESkillTreeType.Character && treeData is { IsLoaded: true })
        {
            DrawTreeEditOverlay(treeData, projector);
        }
        else if (targetNodeIds is { Count: > 0 })
        {
            DrawTreeOverlay(allocatedNodeIds, targetNodeIds, treeData, projector, ignoredBonuses);
        }

        DrawControlPanel(type, treePanel, allocatedNodeIds, targetNodeIds);
    }

    private void DrawControlPanel(ESkillTreeType skillTreeType, TreePanel treePanel, IReadOnlySet<ushort> allocatedNodeIds, IReadOnlySet<ushort> targetNodeIds)
    {
        if (!Settings.ShowControlPanel)
        {
            return;
        }

        var open = true;
        ImGui.SetNextWindowPos(new Vector2(0, 0), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("#treeSwitcher", ref open, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.End();
            return;
        }

        var buildData = skillTreeType == ESkillTreeType.Character ? SelectedBuildData : AtlasBuildData;
        var currentUrl = skillTreeType == ESkillTreeType.Character ? Settings.LastSelectedCharacterUrl : Settings.LastSelectedAtlasUrl;
        var trees = buildData.Trees.Where(x => x.Type == skillTreeType).ToList();
        if (trees.Count == 0)
        {
            ImGui.TextDisabled($"No {(skillTreeType == ESkillTreeType.Character ? "passive" : "atlas")} trees in the selected build.");
            ImGui.TextDisabled("Add some in the plugin settings (Build Edit tab).");
        }

        for (var i = 0; i < trees.Count; i++)
        {
            ImGui.PushID(i);
            ImGui.BeginDisabled(currentUrl == trees[i].SkillTreeUrl);
            if (ImGui.Button($"Load {trees[i].Tag}"))
            {
                LoadUrl(trees[i].SkillTreeUrl);
            }

            ImGui.EndDisabled();
            ImGui.PopID();
        }

        if (targetNodeIds is { Count: > 0 })
        {
            if (_currentTask?.GetAwaiter().IsCompleted == false)
            {
                if (ImGui.Button("Stop operating tree"))
                {
                    _currentTask = null;
                }
            }
            else if (ImGui.Button("Operate tree"))
            {
                _currentTask = ChangeTree(allocatedNodeIds, targetNodeIds, treePanel);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Clicks the visible nodes to match the loaded tree. Hold right mouse button to stop.\nNodes off screen are skipped - pan the tree and run it again.");
            }
        }

        if (skillTreeType == ESkillTreeType.Character && _skillTreeData.IsLoaded)
        {
            if (ImGui.Button(_editorShown ? "Hide path editor" : "Show path editor"))
            {
                _editorShown = !_editorShown;
                _nodeMap.Clear();
                _pathingNodes = null;
            }

            if (_editorShown)
            {
                ImGui.TextDisabled("Click nodes to mark them; the shortest connecting path is shown in blue.");
                var path = _pathingNodes is { IsCompletedSuccessfully: true } ? _pathingNodes.Result : null;
                ImGui.BeginDisabled(path is not { Count: > 0 } || string.IsNullOrWhiteSpace(Settings.SelectedEditBuild));
                if (ImGui.Button($"Add path to build '{Settings.SelectedEditBuild}'") && path != null)
                {
                    EditBuildData.Trees.Add(new TreeConfig.Tree
                    {
                        Tag = $"Path editor, {path.Count} nodes",
                        SkillTreeUrl = PathOfExileUrlDecoder.Encode(path, ESkillTreeType.Character),
                    });
                    SaveEditBuild();
                }

                ImGui.EndDisabled();
            }
        }

        ImGui.End();
    }

    private void DrawTreeOverlay(IReadOnlySet<ushort> allocatedNodeIds, IReadOnlySet<ushort> targetNodeIds, PoeTreeData treeData, TreeProjector projector, int ignoredBonuses)
    {
        var wrongNodes = allocatedNodeIds.Except(targetNodeIds).ToHashSet();
        var missingNodes = targetNodeIds.Except(allocatedNodeIds).ToHashSet();
        var drawnNodes = targetNodeIds.Union(allocatedNodeIds).ToHashSet();

        foreach (var id in drawnNodes)
        {
            if (!projector.TryGetNode(id, out var center, out var radius, out _))
            {
                continue;
            }

            var isAllocated = allocatedNodeIds.Contains(id);
            var isTarget = targetNodeIds.Contains(id);
            var color = isAllocated
                ? isTarget ? Settings.PickedBorderColor.Value : Settings.WrongPickedBorderColor.Value
                : Settings.UnpickedBorderColor.Value;
            Graphics.DrawCircle(center, radius, color, Settings.RingThickness.Value, 32);
        }

        if (Settings.LineWidth.Value > 0 && treeData is { IsLoaded: true })
        {
            foreach (var edge in treeData.Edges)
            {
                if (!drawnNodes.Contains(edge.From) || !drawnNodes.Contains(edge.To))
                {
                    continue;
                }

                var connectionType = wrongNodes.Contains(edge.From) || wrongNodes.Contains(edge.To)
                    ? ConnectionType.Deallocate
                    : missingNodes.Contains(edge.From) || missingNodes.Contains(edge.To)
                        ? ConnectionType.Allocate
                        : ConnectionType.Allocated;
                var color = connectionType switch
                {
                    ConnectionType.Deallocate => Settings.WrongPickedBorderColor.Value,
                    ConnectionType.Allocate => Settings.UnpickedBorderColor.Value,
                    _ => Settings.PickedBorderColor.Value,
                };
                DrawConnection(treeData, projector, edge, color, Settings.LineWidth.Value);
            }
        }

        var textPos = new Vector2(50, 300);
        Graphics.DrawText($"Total Tree Nodes: {targetNodeIds.Count}", textPos, Color.White);
        textPos.Y += 20;
        Graphics.DrawText($"Picked Nodes: {allocatedNodeIds.Count}", textPos, Color.Green);
        textPos.Y += 20;
        Graphics.DrawText($"Missing Nodes: {missingNodes.Count}", textPos, Color.Yellow);
        textPos.Y += 20;
        Graphics.DrawText($"Wrong Picked Nodes: {wrongNodes.Count}", textPos, Color.Red);
        if (ignoredBonuses > 0)
        {
            textPos.Y += 20;
            Graphics.DrawText($"Ignored Campaign Bonuses: {ignoredBonuses}", textPos, Color.Gray);
        }
    }

    private void DrawConnection(PoeTreeData treeData, TreeProjector projector, SkillEdge edge, Color color, float width)
    {
        if (!projector.TryGetNode(edge.From, out var p1, out var r1, out var fit1) ||
            !projector.TryGetNode(edge.To, out var p2, out var r2, out var fit2))
        {
            return;
        }

        if (Settings.CurvedLines && fit1 && fit2 && treeData.GetArc(edge) is var (arcCenter, arcRadius))
        {
            var node1 = treeData.SkillNodes[edge.From];
            var node2 = treeData.SkillNodes[edge.To];
            var a1 = MathF.Atan2(node1.Position.Y - arcCenter.Y, node1.Position.X - arcCenter.X);
            var a2 = MathF.Atan2(node2.Position.Y - arcCenter.Y, node2.Position.X - arcCenter.X);
            var delta = MathF.IEEERemainder(a2 - a1, MathF.PI * 2);
            var sign = MathF.Sign(delta);
            var start = a1 + sign * r1 / projector.FitScale / arcRadius;
            var end = a1 + delta - sign * r2 / projector.FitScale / arcRadius;
            if ((end - start) * sign <= 0)
            {
                return;
            }

            const int segments = 24;
            var points = new Vector2[segments + 1];
            for (var i = 0; i <= segments; i++)
            {
                var angle = start + (end - start) * i / segments;
                points[i] = projector.TreeToScreen(arcCenter + arcRadius * new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
            }

            Graphics.DrawPolyLine(points, color, width);
            return;
        }

        var direction = p2 - p1;
        var length = direction.Length();
        if (length <= r1 + r2)
        {
            return;
        }

        direction /= length;
        Graphics.DrawLine(p1 + direction * r1, p2 - direction * r2, width, color);
    }

    private void DrawTreeEditOverlay(PoeTreeData treeData, TreeProjector projector)
    {
        var pathing = _pathingNodes is { IsCompletedSuccessfully: true } ? _pathingNodes.Result : new HashSet<ushort>();
        var window = GameController.Window.GetWindowRectangleTimeCache;

        foreach (var edge in treeData.Edges)
        {
            if (pathing.Contains(edge.From) && pathing.Contains(edge.To))
            {
                DrawConnection(treeData, projector, edge, Color.DodgerBlue, 5);
            }
        }

        foreach (var node in treeData.SkillNodes.Values)
        {
            if (node.IsIgnored || node.LinkedNodes.Count == 0 || !projector.TryGetNode(node.Id, out var center, out var radius, out _) ||
                center.X < 0 || center.Y < 0 || center.X > window.Width || center.Y > window.Height)
            {
                continue;
            }

            var color = _nodeMap.GetValueOrDefault(node.Id) ? Color.Green : pathing.Contains(node.Id) ? Color.DodgerBlue : Color.FromArgb(160, Color.Red);
            Graphics.DrawCircle(center, radius, color, 2, 24);

            var size = Math.Max(radius * 2, 8);
            ImGui.SetNextWindowPos(center - new Vector2(size / 2));
            ImGui.SetNextWindowSize(new Vector2(size));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new System.Numerics.Vector4(0));
            if (ImGui.Begin($"planter_node_{node.Id}",
                    ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings |
                    ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav))
            {
                ImGui.SetCursorPos(Vector2.Zero);
                if (ImGui.InvisibleButton("button", new Vector2(size)))
                {
                    _nodeMap[node.Id] = !_nodeMap.GetValueOrDefault(node.Id);
                    RecalculatePath(treeData);
                }
            }

            ImGui.End();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
    }

    private void RecalculatePath(PoeTreeData treeData)
    {
        var required = _nodeMap.Where(x => x.Value).Select(x => new Vertex(x.Key)).ToList();
        if (required.Count == 0)
        {
            _pathingNodes = null;
            return;
        }

        _pathingNodes = Task.Run(() =>
        {
            var graph = new Graph(treeData.SkillNodes.Values
                .Where(n => !n.IsOnlyImage)
                .ToDictionary(n => new Vertex(n.Id), n => n.LinkedNodes.Select(l => new Vertex(l)).ToList()));
            return GraphOptimizer.ReduceGraph(graph, required).Select(v => (ushort)v.Id).ToHashSet();
        });
    }

    #endregion

    #region Operate tree

    private async SyncTask<bool> ChangeTree(IReadOnlySet<ushort> allocatedNodeIds, IReadOnlySet<ushort> targetNodeIds, TreePanel panel)
    {
        var passivesById = panel.Passives
            .Where(x => x?.PassiveSkill != null)
            .DistinctBy(x => x.PassiveSkill.PassiveId)
            .ToDictionary(x => x.PassiveSkill.PassiveId);
        var wrongNodes = allocatedNodeIds.Except(targetNodeIds).ToHashSet();
        var nodesToTake = targetNodeIds.Except(allocatedNodeIds).ToHashSet();
        var clickCounts = new Dictionary<int, int>();
        var givenUp = new HashSet<int>();

        while (panel.IsVisible && !Input.IsKeyDown(Keys.RButton))
        {
            var windowRect = GameController.Window.GetWindowRectangleTimeCache;
            var element = wrongNodes
                              .Select(id => passivesById.GetValueOrDefault(id))
                              .FirstOrDefault(x => x is { IsAllocatedForPlan: true, CanDeallocate: true } && IsClickable(x, windowRect, givenUp))
                          ?? nodesToTake
                              .Select(id => passivesById.GetValueOrDefault(id))
                              .FirstOrDefault(x => x is { IsAllocatedForPlan: false, CanAllocate: true } && IsClickable(x, windowRect, givenUp));
            if (element == null)
            {
                break;
            }

            var passive = element.PassiveSkill;
            if (GameController.IngameState.UIHover?.Address == element.Address)
            {
                var count = clickCounts[passive.PassiveId] = clickCounts.GetValueOrDefault(passive.PassiveId) + 1;
                if (count > 3)
                {
                    DebugWindow.LogError($"Passive {passive.PassiveId} ({passive.Name}) did not change after {count - 1} clicks, skipping it");
                    givenUp.Add(passive.PassiveId);
                    continue;
                }

                DebugWindow.LogMsg($"Clicking passive {passive.PassiveId} ({passive.Name})");
                Input.Click(MouseButtons.Left);
            }
            else
            {
                Input.SetCursorPos(windowRect.TopLeft + element.GetClientRectCache.Center);
            }

            await Task.Delay(Settings.OperateClickDelay.Value);
        }

        var remaining = wrongNodes.Count(id => passivesById.GetValueOrDefault(id) is { IsAllocatedForPlan: true }) +
                        nodesToTake.Count(id => passivesById.GetValueOrDefault(id) is { IsAllocatedForPlan: false });
        if (remaining > 0 && panel.IsVisible)
        {
            LogMessage($"Passive tree: {remaining} node(s) still differ. Pan the tree to show them (or free up points) and operate the tree again.", 10);
        }

        if (Settings.OperateTreeAutoApply && panel.IsVisible && !Input.IsKeyDown(Keys.RButton))
        {
            await PressApply(panel);
        }

        return true;
    }

    private bool IsClickable(TreePassiveElement element, RectangleF windowRect, HashSet<int> givenUp)
    {
        if (givenUp.Contains(element.PassiveSkill.PassiveId))
        {
            return false;
        }

        var rect = element.GetClientRectCache;
        var center = rect.Center;
        const float margin = 30;
        return rect.Width >= 1 && center.X > margin && center.Y > margin && center.X < windowRect.Width - margin && center.Y < windowRect.Height - margin;
    }

    private async SyncTask<bool> PressApply(TreePanel panel)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var apply = panel.ApplyButton;
            if (apply is not { IsVisible: true })
            {
                return false;
            }

            if (GameController.IngameState.UIHover?.Address == apply.Address)
            {
                DebugWindow.LogMsg("Clicking Apply");
                Input.Click(MouseButtons.Left);
                return true;
            }

            Input.SetCursorPos(GameController.Window.GetWindowRectangleTimeCache.TopLeft + apply.GetClientRectCache.Center);
            await Task.Delay(Settings.OperateClickDelay.Value);
        }

        return false;
    }

    #endregion
}
