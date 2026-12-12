using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExileCore2.Shared.Helpers;
using Hexa.NET.ImGui;
using PassiveSkillTreePlanter.UrlDecoders;

namespace PassiveSkillTreePlanter.UrlImporters;

public abstract class BaseUrlImporter
{
    protected record FetchedTree(List<ushort> Passives, string Name, string Url, ESkillTreeType TreeType, bool CanSelectProgress);

    private int _selectedProgress = -1;
    private int _selectedVariant;
    private CancellationTokenSource _dataFetchCancellation;
    private Task<List<FetchedTree>> _dataFetchTask;
    private string _urlInput = "";

    protected abstract string Name { get; }
    protected virtual string InputHint => "Url";
    protected virtual uint UrlMaxLength => 200;
    protected abstract Task<List<FetchedTree>> FetchTrees(string url, CancellationToken cancellationToken);
    protected abstract bool IsValidUrl(string url);

    public TreeConfig.Tree DrawAddInterface()
    {
        if (!ImGui.TreeNode($"Import {Name} build"))
        {
            return null;
        }

        if (ImGui.InputTextWithHint("##input", InputHint, ref _urlInput, UrlMaxLength))
        {
            _selectedProgress = -1;
            _selectedVariant = 0;
            _dataFetchCancellation?.Cancel();
            _dataFetchCancellation = null;
            _dataFetchTask = null;
            if (IsValidUrl(_urlInput))
            {
                _dataFetchCancellation = new CancellationTokenSource();
                var url = _urlInput;
                var token = _dataFetchCancellation.Token;
                _dataFetchTask = Task.Run(() => FetchTrees(url, token), token);
            }
        }

        if (!string.IsNullOrWhiteSpace(_urlInput) && !IsValidUrl(_urlInput))
        {
            ImGui.TextColored(Color.Red.ToImguiVec4(), $"Not a valid {Name} url");
        }

        var task = _dataFetchTask;
        if (task is { IsCompletedSuccessfully: true })
        {
            var result = task.Result;
            if (result is not { Count: > 0 })
            {
                ImGui.TextColored(Color.Red.ToImguiVec4(), "No trees in the requested build");
            }
            else
            {
                _selectedVariant = Math.Clamp(_selectedVariant, 0, result.Count - 1);
                var hasName = !string.IsNullOrEmpty(result[_selectedVariant]?.Name);
                if (result.Count != 1)
                {
                    if (ImGui.SliderInt("Tree", ref _selectedVariant, 0, result.Count - 1, hasName ? result[_selectedVariant].Name : null,
                            ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.NoInput))
                    {
                        _selectedProgress = result[_selectedVariant]?.Passives?.Count ?? 0;
                    }
                }

                if (_selectedProgress == -1)
                {
                    _selectedProgress = result[_selectedVariant]?.Passives?.Count ?? 0;
                }

                var selected = result[_selectedVariant];
                if (selected?.Passives == null)
                {
                    ImGui.TextColored(Color.Red.ToImguiVec4(), "Selected tree does not contain valid build data");
                }
                else
                {
                    if (selected.CanSelectProgress)
                    {
                        ImGui.SliderInt("Progress", ref _selectedProgress, 0, selected.Passives.Count, ImGuiSliderFlags.AlwaysClamp | ImGuiSliderFlags.NoInput);
                    }
                    else
                    {
                        _selectedProgress = selected.Passives.Count;
                    }

                    ImGui.TextDisabled($"{selected.Passives.Count} nodes ({selected.TreeType})");
                    if (ImGui.Button("Import"))
                    {
                        ImGui.TreePop();
                        var tree = new TreeConfig.Tree
                        {
                            Tag = hasName
                                ? $"{selected.Name}, {_selectedProgress} pts"
                                : $"{Name} import{(string.IsNullOrEmpty(selected.Url) ? "" : $" ({selected.Url})")}, {_selectedProgress} pts",
                            SkillTreeUrl = PathOfExileUrlDecoder.Encode(selected.Passives.Take(_selectedProgress), selected.TreeType),
                        };
                        if (result.Count != 1)
                        {
                            _selectedVariant = Math.Min(_selectedVariant + 1, result.Count - 1);
                            _selectedProgress = result[_selectedVariant]?.Passives?.Count ?? 0;
                        }

                        return tree;
                    }
                }
            }
        }
        else if (task is { IsCompleted: false })
        {
            ImGui.Text("Loading the build data...");
        }
        else if (task is { IsCompleted: true })
        {
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Color.Red.ToImguiVec4(), $"Data fetch failed: {task.Exception?.GetBaseException().Message}");
            ImGui.PopTextWrapPos();
        }

        ImGui.TreePop();
        return null;
    }
}
