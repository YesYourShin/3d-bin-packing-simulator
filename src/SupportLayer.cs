using System;
using System.Collections.Generic;

namespace BinPacking
{
    // With full support, every vertical column is solid up to its exposed top.
    // Each layer stores disjoint tiles of that top at one particular height.
    internal sealed class SupportLayer
    {
        private readonly List<Cuboid> tiles = new List<Cuboid>();
        private readonly List<Cuboid> rectangles = new List<Cuboid>();
        private bool dirty;
        public readonly int Z;
        private readonly int clearance;
        public bool Empty => tiles.Count == 0;

        public SupportLayer(int z, int ceiling)
        {
            Z = z;
            clearance = ceiling - z;
        }

        public void Expose(Cuboid face)
        {
            var left = face.X;
            var right = face.Right;
            var front = face.Y;
            var back = face.Back;
            // Merge full shared edges to keep regular grids inexpensive.
            for (var i = tiles.Count - 1; i >= 0; i--)
            {
                var tile = tiles[i];
                if (tile.Y == front && tile.Back == back && (tile.Right == left || tile.X == right))
                {
                    left = Math.Min(left, tile.X);
                    right = Math.Max(right, tile.Right);
                }
                else if (tile.X == left && tile.Right == right && (tile.Back == front || tile.Y == back))
                {
                    front = Math.Min(front, tile.Y);
                    back = Math.Max(back, tile.Back);
                }
                else continue;
                tiles.RemoveAt(i);
            }
            AddTile(left, front, right, back);
            dirty = true;
        }

        public void Cover(Cuboid face)
        {
            for (var i = tiles.Count - 1; i >= 0; i--)
            {
                var tile = tiles[i];
                if (!Overlaps(tile, face)) continue;
                tiles.RemoveAt(i);
                var left = Math.Max(tile.X, face.X);
                var right = Math.Min(tile.Right, face.Right);
                AddTile(tile.X, tile.Y, left, tile.Back);
                AddTile(right, tile.Y, tile.Right, tile.Back);
                AddTile(left, tile.Y, right, face.Y);
                AddTile(left, face.Back, right, tile.Back);
            }
            dirty = true;
        }

        private void AddTile(int left, int front, int right, int back)
        {
            if (right <= left || back <= front) return;
            tiles.Add(new Cuboid(left, front, Z, new Size3(right - left, back - front, clearance)));
        }

        public bool Covers(Cuboid face)
        {
            long area = 0;
            foreach (var tile in tiles)
            {
                if (!Overlaps(tile, face)) continue;
                var width = Math.Min(tile.Right, face.Right) - Math.Max(tile.X, face.X);
                var depth = Math.Min(tile.Back, face.Back) - Math.Max(tile.Y, face.Y);
                area += (long)width * depth;
            }
            return area == face.Size.Footprint;
        }

        private static bool Overlaps(Cuboid a, Cuboid b) =>
            a.X < b.Right && b.X < a.Right && a.Y < b.Back && b.Y < a.Back;

        // Sweep bands between tile edges. At each back edge a monotone stack
        // enumerates supported rectangles spanning any number of adjacent tiles.
        // Coordinates are compressed by edges, independent of physical dimensions.
        public List<Cuboid> Spaces(Func<bool> expired)
        {
            if (!dirty) return rectangles;
            rectangles.Clear();
            if (tiles.Count < 2)
            {
                rectangles.AddRange(tiles);
                dirty = false;
                return rectangles;
            }

            var xs = new SortedSet<int>();
            var ys = new SortedSet<int>();
            foreach (var tile in tiles)
            {
                xs.Add(tile.X);
                xs.Add(tile.Right);
                ys.Add(tile.Y);
                ys.Add(tile.Back);
            }
            var x = new int[xs.Count];
            xs.CopyTo(x);
            var spans = new int[x.Length];
            var starts = new int[x.Length];
            var depths = new int[x.Length];
            var active = new bool[x.Length];
            var front = ys.Min;
            foreach (var back in ys)
            {
                if (back == front) continue;
                if (expired()) return rectangles;
                Array.Clear(active, 0, active.Length);
                foreach (var tile in tiles)
                {
                    if (tile.Y > front || tile.Back < back) continue;
                    var first = Array.BinarySearch(x, tile.X);
                    for (var i = first; x[i] < tile.Right; i++) active[i] = true;
                }

                var stackSize = 0;
                // The final coordinate has no tile to its right and drains the stack.
                for (var i = 0; i < x.Length; i++)
                {
                    var depth = active[i] ? spans[i] + back - front : 0;
                    spans[i] = depth;
                    var start = x[i];
                    while (stackSize > 0 && depths[stackSize - 1] > depth)
                    {
                        stackSize--;
                        start = starts[stackSize];
                        var length = depths[stackSize];
                        rectangles.Add(new Cuboid(start, back - length, Z,
                            new Size3(x[i] - start, length, clearance)));
                    }
                    if (depth > 0 && (stackSize == 0 || depths[stackSize - 1] < depth))
                    {
                        starts[stackSize] = start;
                        depths[stackSize++] = depth;
                    }
                }
                front = back;
            }
            dirty = false;
            return rectangles;
        }
    }
}
