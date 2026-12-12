using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ExileCore2.PoEMemory.Elements;
using PassiveSkillTreePlanter.SkillTree;

namespace PassiveSkillTreePlanter;

/// <summary>
/// Maps tree nodes to screen positions for one frame.
/// The in-game passive elements are the source of truth; an affine fit from tree.json coordinates to the element
/// positions is used for arcs and for nodes whose element can't be found.
/// </summary>
internal sealed class TreeProjector
{
    private readonly IReadOnlyDictionary<ushort, TreePassiveElement> _elements;
    private readonly PoeTreeData _data;
    private readonly Dictionary<ushort, (Vector2 Center, float Radius, bool OnFit)?> _frameCache = new();
    private Matrix3x2 _transform;
    private float _tolerance;

    public bool HasFit { get; private set; }

    /// <summary>Screen pixels per tree unit (geometric mean of the fitted axes)</summary>
    public float FitScale { get; private set; }

    public float RingScale { get; init; } = 1f;

    public TreeProjector(IReadOnlyDictionary<ushort, TreePassiveElement> elements, PoeTreeData data, IEnumerable<ushort> fitSample)
    {
        _elements = elements ?? new Dictionary<ushort, TreePassiveElement>();
        _data = data;
        if (data is { IsLoaded: true } && fitSample != null)
        {
            Fit(fitSample);
        }
    }

    private void Fit(IEnumerable<ushort> fitSample)
    {
        var pairs = new List<(Vector2 Tree, Vector2 Screen, float Size)>();
        foreach (var id in fitSample)
        {
            if (_data.SkillNodes.TryGetValue(id, out var node) && TryGetElementRect(id, out var center, out var size))
            {
                pairs.Add((node.Position, center, size));
            }
        }

        if (pairs.Count < 4)
        {
            return;
        }

        var treeMean = pairs.Aggregate(Vector2.Zero, (a, p) => a + p.Tree) / pairs.Count;
        var screenMean = pairs.Aggregate(Vector2.Zero, (a, p) => a + p.Screen) / pairs.Count;
        double sxx = 0, sxy = 0, syy = 0, bxX = 0, bxY = 0, byX = 0, byY = 0;
        foreach (var (tree, screen, _) in pairs)
        {
            var p = tree - treeMean;
            var q = screen - screenMean;
            sxx += p.X * p.X;
            sxy += p.X * p.Y;
            syy += p.Y * p.Y;
            bxX += p.X * q.X;
            bxY += p.Y * q.X;
            byX += p.X * q.Y;
            byY += p.Y * q.Y;
        }

        var det = sxx * syy - sxy * sxy;
        if (Math.Abs(det) < 1e-6)
        {
            return;
        }

        // least squares for screen = L * tree + t, solved per screen axis
        var m11 = (float)((syy * bxX - sxy * bxY) / det);
        var m21 = (float)((sxx * bxY - sxy * bxX) / det);
        var m12 = (float)((syy * byX - sxy * byY) / det);
        var m22 = (float)((sxx * byY - sxy * byX) / det);
        var linear = new Matrix3x2(m11, m12, m21, m22, 0, 0);
        var offset = screenMean - Vector2.Transform(treeMean, linear);
        var transform = new Matrix3x2(m11, m12, m21, m22, offset.X, offset.Y);
        var scale = MathF.Sqrt(MathF.Abs(m11 * m22 - m12 * m21));
        if (!(scale > 0) || float.IsNaN(scale))
        {
            return;
        }

        var rms = MathF.Sqrt(pairs.Average(p => Vector2.DistanceSquared(Vector2.Transform(p.Tree, transform), p.Screen)));
        var sizes = pairs.Select(p => p.Size).OrderBy(x => x).ToList();
        var medianSize = sizes[sizes.Count / 2];
        _transform = transform;
        FitScale = scale;
        _tolerance = MathF.Max(4, medianSize * 0.35f);
        HasFit = rms < MathF.Max(3, medianSize * 0.25f);
    }

    private bool TryGetElementRect(ushort id, out Vector2 center, out float size)
    {
        center = default;
        size = 0;
        if (!_elements.TryGetValue(id, out var element) || element == null)
        {
            return false;
        }

        var rect = element.GetClientRectCache;
        if (rect.Width < 1 || rect.Height < 1)
        {
            return false;
        }

        center = new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        size = MathF.Max(rect.Width, rect.Height);
        return true;
    }

    public Vector2 TreeToScreen(Vector2 treePosition) => Vector2.Transform(treePosition, _transform);

    /// <param name="onFit">true when the node's screen position agrees with the fitted transform, so arcs through it can be drawn</param>
    public bool TryGetNode(ushort id, out Vector2 center, out float radius, out bool onFit)
    {
        if (!_frameCache.TryGetValue(id, out var cached))
        {
            cached = Compute(id);
            _frameCache[id] = cached;
        }

        if (cached is { } value)
        {
            (center, radius, onFit) = value;
            return true;
        }

        center = default;
        radius = 0;
        onFit = false;
        return false;
    }

    private (Vector2, float, bool)? Compute(ushort id)
    {
        SkillNode node = null;
        _data?.SkillNodes.TryGetValue(id, out node);
        if (TryGetElementRect(id, out var center, out var size))
        {
            var onFit = HasFit && node != null && Vector2.Distance(TreeToScreen(node.Position), center) < _tolerance;
            return (center, size / 2 * RingScale, onFit);
        }

        if (HasFit && node != null && node.AscendancyName == null)
        {
            return (TreeToScreen(node.Position), node.Size / 2 * FitScale * RingScale, true);
        }

        return null;
    }
}
