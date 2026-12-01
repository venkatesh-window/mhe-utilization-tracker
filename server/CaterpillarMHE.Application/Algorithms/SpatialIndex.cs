namespace CaterpillarMHE.Application.Algorithms;

public readonly record struct BoundingBox2D(double MinX, double MinY, double MaxX, double MaxY)
{
    public bool Intersects(BoundingBox2D other) =>
        MinX <= other.MaxX && MaxX >= other.MinX &&
        MinY <= other.MaxY && MaxY >= other.MinY;

    public static BoundingBox2D Union(IEnumerable<BoundingBox2D> boxes)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;

        foreach (var b in boxes)
        {
            if (b.MinX < minX) minX = b.MinX;
            if (b.MinY < minY) minY = b.MinY;
            if (b.MaxX > maxX) maxX = b.MaxX;
            if (b.MaxY > maxY) maxY = b.MaxY;
        }

        return new BoundingBox2D(minX, minY, maxX, maxY);
    }
}

/// <summary>
/// 2D R-Tree Spatial Index (bulk-loaded STR-Tree matching RBush bounding-box query semantics).
/// </summary>
public sealed class SpatialIndex<T>
{
    private const int MaxNodeEntries = 9;

    public sealed record Entry(BoundingBox2D Box, T Value);

    private sealed class Node
    {
        public BoundingBox2D Box { get; set; }
        public List<Node>? Children { get; set; }
        public List<Entry>? Leaves { get; set; }
        public bool IsLeaf => Leaves is not null;
    }

    private Node? _root;

    public void Clear()
    {
        _root = null;
    }

    public void Load(IReadOnlyList<Entry> entries)
    {
        _root = null;
        if (entries.Count == 0) return;

        var leafNodes = new List<Node>();
        var sortedByX = entries.OrderBy(e => (e.Box.MinX + e.Box.MaxX) * 0.5).ToList();
        int sliceCapacity = (int)Math.Ceiling(Math.Sqrt(Math.Ceiling((double)sortedByX.Count / MaxNodeEntries))) * MaxNodeEntries;
        sliceCapacity = Math.Max(MaxNodeEntries, sliceCapacity);

        for (int i = 0; i < sortedByX.Count; i += sliceCapacity)
        {
            var slice = sortedByX.Skip(i).Take(sliceCapacity)
                .OrderBy(e => (e.Box.MinY + e.Box.MaxY) * 0.5)
                .ToList();

            for (int j = 0; j < slice.Count; j += MaxNodeEntries)
            {
                var chunk = slice.Skip(j).Take(MaxNodeEntries).ToList();
                leafNodes.Add(new Node
                {
                    Leaves = chunk,
                    Box = BoundingBox2D.Union(chunk.Select(c => c.Box))
                });
            }
        }

        _root = BuildTreeLevel(leafNodes);
    }

    private static Node BuildTreeLevel(List<Node> nodes)
    {
        if (nodes.Count == 1) return nodes[0];

        var sorted = nodes.OrderBy(n => (n.Box.MinX + n.Box.MaxX) * 0.5).ToList();
        var parentLevel = new List<Node>();

        for (int i = 0; i < sorted.Count; i += MaxNodeEntries)
        {
            var chunk = sorted.Skip(i).Take(MaxNodeEntries).ToList();
            parentLevel.Add(new Node
            {
                Children = chunk,
                Box = BoundingBox2D.Union(chunk.Select(c => c.Box))
            });
        }

        return BuildTreeLevel(parentLevel);
    }

    public List<T> Search(BoundingBox2D query)
    {
        var results = new List<T>();
        if (_root is null) return results;

        var stack = new Stack<Node>();
        stack.Push(_root);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!node.Box.Intersects(query)) continue;

            if (node.IsLeaf)
            {
                foreach (var entry in node.Leaves!)
                {
                    if (entry.Box.Intersects(query))
                    {
                        results.Add(entry.Value);
                    }
                }
            }
            else if (node.Children is not null)
            {
                foreach (var child in node.Children)
                {
                    if (child.Box.Intersects(query))
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        return results;
    }
}
