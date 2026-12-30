using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace BinPacking
{
    internal static class Packer
    {
        public static Solution Solve(ContainerType[] containers, ItemType[] items, bool thorough, CancellationToken cancellation)
        {
            var timer = Stopwatch.StartNew();
            var timeLimit = thorough ? TimeSpan.FromSeconds(7) : TimeSpan.FromSeconds(1.8);
            var deadline = new Deadline(timer, timeLimit, cancellation);
            var fittingTypes = items.Select(item => containers
                .Select((box, index) => new { Box = box, Index = index })
                .Where(entry => item.Rotations.Any(new Cuboid(0, 0, 0, entry.Box.Inner).Fits))
                .Select(entry => entry.Index).ToArray()).ToArray();

            var possible = Enumerable.Range(0, items.Length).Where(i => fittingTypes[i].Length != 0).ToArray();
            var total = items.Sum(item => (long)item.Quantity);
            var byCapacity = Enumerable.Range(0, containers.Length)
                .OrderByDescending(i => containers[i].Inner.Volume).ToArray();
            var totalCapacity = containers.Aggregate(BigInteger.Zero, (sum, box) => sum + (BigInteger)box.Inner.Volume * box.Quantity);
            var bySmallest = possible.OrderBy(i => items[i].Size.Volume).ToArray();
            var countUpper = CountUpperBound(items, bySmallest, totalCapacity);
            var best = new Solution { Total = total };
            var trials = 0;

            for (var trial = 0; possible.Length != 0 && trial < (thorough ? 48 : 16) && !deadline.Expired; trial++)
            {
                var maxBoxes = trial >= 12 && trial % 3 == 0 && best.Count == countUpper &&
                    best.Boxes.Count > 1 ? best.Boxes.Count - 1 : int.MaxValue;
                var order = OrderItems(items, possible, fittingTypes, trial);
                var candidate = RunTrial(containers, items, fittingTypes, order, trial, maxBoxes, deadline);
                trials++;
                if (IsBetter(candidate, best))
                    best = candidate;

                if (best.Count == countUpper && best.Capacity == best.Volume &&
                    best.Boxes.Count == BoxLowerBound(containers, byCapacity, SmallestVolume(items, bySmallest, best.Count)))
                    break;
            }

            cancellation.ThrowIfCancellationRequested();
            best.Total = total;
            best.CountCertified = best.Count == countUpper;
            var minimumVolume = SmallestVolume(items, bySmallest, best.Count);
            best.BoxesCertified = best.CountCertified &&
                best.Boxes.Count == BoxLowerBound(containers, byCapacity, minimumVolume);
            best.TimedOut = timer.Elapsed >= timeLimit;
            best.Trials = trials;
            best.Elapsed = timer.Elapsed;
            return best;
        }

        private static int[] OrderItems(ItemType[] items, int[] possible, int[][] fittingTypes, int trial)
        {
            switch (trial % 8)
            {
                case 0: return possible.OrderByDescending(i => items[i].Size.Volume).ToArray();
                case 1: return possible.OrderBy(i => items[i].Size.Volume).ToArray();
                case 2: return possible.OrderBy(i => fittingTypes[i].Length)
                    .ThenByDescending(i => items[i].Size.Longest).ToArray();
                case 3: return possible.OrderByDescending(i => items[i].Rotations.Max(size => size.Footprint)).ToArray();
                case 4: return possible.OrderByDescending(i => items[i].Size.Longest).ToArray();
                case 5: return possible.OrderByDescending(i => items[i].Quantity).ThenBy(i => items[i].Size.Volume).ToArray();
                default:
                    var random = new Random(1709 + trial);
                    return possible.OrderBy(i => random.Next()).ToArray();
            }
        }

        private static Solution RunTrial(ContainerType[] containers, ItemType[] items, int[][] fittingTypes,
            int[] order, int trial, int maxBoxes, Deadline deadline)
        {
            var solution = new Solution();
            var open = new List<Bin>();
            var stock = containers.Select(type => type.Quantity).ToArray();

            foreach (var itemIndex in order)
            {
                var item = items[itemIndex];
                var boxChoices = OrderContainers(containers, fittingTypes[itemIndex], item, trial);
                // A rejected box cannot fit a later copy of the same item unless a placement changes it.
                var firstCandidate = 0;
                for (var unit = 0; unit < item.Quantity && !deadline.Expired; unit++)
                {
                    var placed = false;
                    for (; firstCandidate < open.Count; firstCandidate++)
                    {
                        if (deadline.Expired) break;
                        var bin = open[firstCandidate];
                        if (bin.AvailableVolume < item.Size.Volume ||
                            !bin.TryFind(item, trial, out var position))
                            continue;
                        bin.Place(item, position);
                        placed = true;
                        break;
                    }

                    if (!placed && open.Count < maxBoxes && !deadline.Expired)
                    {
                        foreach (var index in boxChoices)
                        {
                            if (stock[index] == 0) continue;
                            var bin = new Bin(containers[index]);
                            if (!bin.TryFind(item, trial, out var position)) continue;
                            bin.Place(item, position);
                            stock[index]--;
                            open.Add(bin);
                            solution.Boxes.Add(bin.Box);
                            solution.Capacity += bin.Box.Type.Inner.Volume;
                            placed = true;
                            break;
                        }
                    }

                    if (!placed) break;
                    solution.Count++;
                    solution.Volume += item.Size.Volume;
                }
                if (deadline.Expired) break;
            }
            return solution;
        }

        private static int[] OrderContainers(ContainerType[] containers, int[] indices, ItemType item, int trial)
        {
            switch ((trial / 2 + trial % 2) % 4)
            {
                case 0: return indices.OrderByDescending(i => containers[i].Inner.Volume).ToArray();
                case 1: return indices.OrderBy(i => containers[i].Inner.Volume).ToArray();
                case 2: return indices.OrderByDescending(i => GridFit(containers[i].Inner, item))
                    .ThenBy(i => containers[i].Inner.Volume).ToArray();
                default: return indices.OrderByDescending(i =>
                        (double)GridFit(containers[i].Inner, item) * item.Size.Volume / containers[i].Inner.Volume)
                    .ThenByDescending(i => containers[i].Inner.Volume).ToArray();
            }
        }

        private static long GridFit(Size3 box, ItemType item) => item.Rotations.Max(size =>
            (long)(box.X / size.X) * (box.Y / size.Y) * (box.Z / size.Z));

        private static bool IsBetter(Solution candidate, Solution best)
        {
            if (candidate.Count != best.Count) return candidate.Count > best.Count;
            if (candidate.Boxes.Count != best.Boxes.Count) return candidate.Boxes.Count < best.Boxes.Count;
            if (candidate.Capacity == 0 || best.Capacity == 0) return false;
            if (candidate.Fill != best.Fill) return candidate.Fill > best.Fill;
            return candidate.Capacity < best.Capacity;
        }

        private static long CountUpperBound(ItemType[] items, int[] bySmallest, BigInteger capacity)
        {
            long count = 0;
            foreach (var i in bySmallest)
            {
                var volume = items[i].Size.Volume;
                var quantity = (long)BigInteger.Min(items[i].Quantity, capacity / volume);
                count += quantity;
                capacity -= (BigInteger)quantity * volume;
                if (quantity < items[i].Quantity) break;
            }
            return count;
        }

        private static decimal SmallestVolume(ItemType[] items, int[] bySmallest, long count)
        {
            decimal sum = 0;
            foreach (var i in bySmallest)
            {
                var quantity = Math.Min(items[i].Quantity, count);
                sum += (decimal)quantity * items[i].Size.Volume;
                count -= quantity;
                if (count == 0) break;
            }
            return sum;
        }

        private static long BoxLowerBound(ContainerType[] types, int[] byCapacity, decimal volume)
        {
            long count = 0;
            foreach (var i in byCapacity)
            {
                if (volume <= 0) break;
                var unit = types[i].Inner.Volume;
                var quantity = (long)Math.Min(types[i].Quantity, decimal.Ceiling(volume / unit));
                count += quantity;
                volume -= (decimal)unit * quantity;
            }
            return count;
        }

        private sealed class Deadline
        {
            private readonly Stopwatch timer;
            private readonly TimeSpan limit;
            private readonly CancellationToken cancellation;

            public Deadline(Stopwatch timer, TimeSpan limit, CancellationToken cancellation)
            {
                this.timer = timer;
                this.limit = limit;
                this.cancellation = cancellation;
            }

            public bool Expired => cancellation.IsCancellationRequested || timer.Elapsed >= limit;
        }

        private sealed class Bin
        {
            private const int FreeSpaceLimit = 72;
            private readonly List<Cuboid> spaces = new List<Cuboid>();
            private readonly List<Cuboid> split = new List<Cuboid>();
            private readonly Dictionary<int, List<Cuboid>> supportByHeight = new Dictionary<int, List<Cuboid>>();
            public readonly PackedBox Box;
            public long AvailableVolume => Box.Type.Inner.Volume - Box.Volume;

            public Bin(ContainerType type)
            {
                Box = new PackedBox(type);
                spaces.Add(new Cuboid(0, 0, 0, type.Inner));
            }

            public bool TryFind(ItemType item, int trial, out Cuboid best)
            {
                best = default;
                var score = double.PositiveInfinity;
                foreach (var space in spaces)
                {
                    foreach (var size in item.Rotations)
                    {
                        if (!space.Fits(size)) continue;
                        var maxX = space.Right - size.X;
                        var maxY = space.Back - size.Y;
                        var xCount = maxX == space.X ? 1 : 2;
                        var yCount = maxY == space.Y ? 1 : 2;
                        for (var ix = 0; ix < xCount; ix++)
                        for (var iy = 0; iy < yCount; iy++)
                        {
                            var candidate = new Cuboid(ix == 0 ? space.X : maxX, iy == 0 ? space.Y : maxY, space.Z, size);
                            var rank = Score(candidate, space, trial);
                            if (rank >= score || !HasSupport(candidate)) continue;
                            score = rank;
                            best = candidate;
                        }
                    }
                }
                return !double.IsPositiveInfinity(score);
            }

            private double Score(Cuboid candidate, Cuboid space, int trial)
            {
                var room = Box.Type.Inner;
                var x = trial % 2 == 0 ? candidate.X : room.X - candidate.Right;
                var y = trial % 4 < 2 ? candidate.Y : room.Y - candidate.Back;
                var side = (double)x / room.X * 0.65 + (double)y / room.Y * 0.33;
                var size = candidate.Size;
                var nearWall = Math.Min(space.Size.X - size.X, space.Size.Y - size.Y);
                switch ((trial / 4) % 4)
                {
                    case 0: return candidate.Z + side - (double)size.Footprint / room.Footprint * 0.12;
                    case 1: return candidate.Z + side + (double)nearWall / room.Longest * 0.35;
                    case 2: return candidate.Z + side + (double)size.Z / room.Z * 0.45;
                    default: return candidate.Top + side + (double)nearWall / room.Longest * 0.25;
                }
            }

            private bool HasSupport(Cuboid candidate)
            {
                if (candidate.Z == 0) return true;
                if (!supportByHeight.TryGetValue(candidate.Z, out var supports)) return false;
                long covered = 0;
                foreach (var support in supports)
                {
                    var x = Math.Min(candidate.Right, support.Right) - Math.Max(candidate.X, support.X);
                    var y = Math.Min(candidate.Back, support.Back) - Math.Max(candidate.Y, support.Y);
                    if (x > 0 && y > 0) covered += (long)x * y;
                    if (covered >= candidate.Size.Footprint) return true;
                }
                return false;
            }

            public void Place(ItemType item, Cuboid bounds)
            {
                Box.Add(item, bounds);
                if (!supportByHeight.TryGetValue(bounds.Top, out var supports))
                {
                    supports = new List<Cuboid>();
                    supportByHeight.Add(bounds.Top, supports);
                }
                supports.Add(bounds);

                split.Clear();
                foreach (var space in spaces)
                {
                    if (!space.Intersects(bounds))
                    {
                        split.Add(space);
                        continue;
                    }
                    SplitAround(space, bounds);
                }

                spaces.Clear();
                foreach (var space in split)
                {
                    if (spaces.Any(existing => existing.Contains(space))) continue;
                    for (var i = spaces.Count - 1; i >= 0; i--)
                    {
                        if (space.Contains(spaces[i])) spaces.RemoveAt(i);
                    }
                    spaces.Add(space);
                }

                if (spaces.Count <= FreeSpaceLimit) return;
                spaces.Sort((a, b) =>
                {
                    var comparison = b.Size.Volume.CompareTo(a.Size.Volume);
                    return comparison != 0 ? comparison : a.Z.CompareTo(b.Z);
                });
                spaces.RemoveRange(FreeSpaceLimit, spaces.Count - FreeSpaceLimit);
            }

            private void SplitAround(Cuboid space, Cuboid used)
            {
                if (used.X > space.X) AddSpace(space.X, space.Y, space.Z, used.X, space.Back, space.Top);
                if (used.Right < space.Right) AddSpace(used.Right, space.Y, space.Z, space.Right, space.Back, space.Top);
                if (used.Y > space.Y) AddSpace(space.X, space.Y, space.Z, space.Right, used.Y, space.Top);
                if (used.Back < space.Back) AddSpace(space.X, used.Back, space.Z, space.Right, space.Back, space.Top);
                if (used.Z > space.Z) AddSpace(space.X, space.Y, space.Z, space.Right, space.Back, used.Z);
                if (used.Top < space.Top) AddSpace(space.X, space.Y, used.Top, space.Right, space.Back, space.Top);
            }

            private void AddSpace(int x, int y, int z, int right, int back, int top) =>
                split.Add(new Cuboid(x, y, z, new Size3(right - x, back - y, top - z)));
        }
    }
}
