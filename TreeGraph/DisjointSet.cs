using System.Collections.Generic;

namespace PassiveSkillTreePlanter.TreeGraph;

public class DisjointSet<T>
{
    private readonly Dictionary<T, int> _entityToIndexMap = new();
    private readonly List<int> _setRoots = new();
    private readonly List<int> _setSizes = new();

    public int Count { get; private set; }
    public IReadOnlyCollection<T> Keys => _entityToIndexMap.Keys;

    public void AddComponent(T key)
    {
        var index = _entityToIndexMap.Count;
        _entityToIndexMap[key] = index;
        _setRoots.Add(index);
        _setSizes.Add(1);
        Count++;
    }

    public bool IsMapped(T key) => _entityToIndexMap.ContainsKey(key);

    public int FindSetId(T p)
    {
        var index = _entityToIndexMap[p];
        var root = index;
        while (root != _setRoots[root])
        {
            root = _setRoots[root];
        }

        while (index != root)
        {
            var next = _setRoots[index];
            _setRoots[index] = root;
            index = next;
        }

        return root;
    }

    public bool AreConnected(T p, T q) => FindSetId(p) == FindSetId(q);

    public bool MergeSets(T p, T q)
    {
        var rootP = FindSetId(p);
        var rootQ = FindSetId(q);
        if (rootP == rootQ)
        {
            return false;
        }

        if (_setSizes[rootP] < _setSizes[rootQ])
        {
            _setRoots[rootP] = rootQ;
            _setSizes[rootQ] += _setSizes[rootP];
        }
        else
        {
            _setRoots[rootQ] = rootP;
            _setSizes[rootP] += _setSizes[rootQ];
        }

        Count--;
        return true;
    }
}
