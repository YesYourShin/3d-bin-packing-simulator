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

            for (var trial = 0; possible.Length != 0 && trial < (thorough ? 96 : 32) && !deadline.Expired; trial++)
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
            var unplaced = new List<(ItemType Item, int Count)>();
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
                        if (!bin.TryFind(item, trial, out var position)) continue;
                        bin.Place(item, position);
                        placed = true;
                        break;
                    }

                    if (!placed && open.Count < maxBoxes && !deadline.Expired)
                    {
                        foreach (var index in boxChoices)
                        {
                            if (stock[index] == 0) continue;
                            var bin = new Bin(containers[index], deadline);
                            if (!bin.TryFind(item, trial, out var position)) continue;
                            bin.Place(item, position);
                            stock[index]--;
                            open.Add(bin);
                            placed = true;
                            break;
                        }
                    }

                    if (!placed)
                    {
                        unplaced.Add((item, item.Quantity - unit));
                        break;
                    }
                    solution.Count++;
                    solution.Volume += item.Size.Volume;
                }
                if (deadline.Expired) break;
            }
            if (!deadline.Expired)
            {
                // Keep the most filled box first when comparing equivalent plans.
                open.Sort((a, b) => b.Box.Fill.CompareTo(a.Box.Fill));
                Consolidate(open, unplaced, solution, trial, deadline);
                if (unplaced.All(entry => entry.Count == 0) &&
                    TrySmallerBoxes(open, containers, stock, trial, deadline))
                    Consolidate(open, unplaced, solution, trial, deadline);
            }
            foreach (var bin in open)
            {
                if (bin.Box.Items.Count == 0) continue;
                solution.Boxes.Add(bin.Box);
                solution.Capacity += bin.Box.Type.Inner.Volume;
            }
            return solution;
        }

        private static bool TrySmallerBoxes(List<Bin> bins, ContainerType[] containers, int[] stock,
            int trial, Deadline deadline)
        {
            if (containers.Length < 2 || deadline.Expired) return false;
            var changed = false;
            var ascending = Enumerable.Range(0, containers.Length).OrderBy(i => containers[i].Inner.Volume).ToArray();
            for (var i = bins.Count - 1; i >= 0 && !deadline.Expired; i--)
            {
                var box = bins[i].Box;
                if (box.Items.Count == 0) continue;
                foreach (var index in ascending)
                {
                    var capacity = containers[index].Inner.Volume;
                    if (capacity >= box.Type.Inner.Volume || deadline.Expired) break;
                    if (stock[index] == 0 || capacity < box.Volume) continue;
                    var replacement = new Bin(containers[index], deadline);
                    foreach (var placement in box.Items)
                    {
                        if (deadline.Expired || !replacement.TryFind(placement.Item, trial, out var slot)) break;
                        replacement.Place(placement.Item, slot);
                    }
                    if (replacement.Box.Items.Count != box.Items.Count) continue;
                    stock[index]--;
                    stock[Array.IndexOf(containers, box.Type)]++;
                    bins[i] = replacement;
                    changed = true;
                    break;
                }
            }
            return changed;
        }

        private static void Consolidate(List<Bin> bins, List<(ItemType Item, int Count)> unplaced,
            Solution solution, int trial, Deadline deadline)
        {
            // Only lift exposed items. Every move goes to an earlier box, so a
            // later pass can use newly exposed surfaces without cycling.
            bool changed;
            do
            {
                changed = false;
                for (var target = 0; target < bins.Count && !deadline.Expired; target++)
                {
                    var destination = bins[target];
                    if (destination.Box.Items.Count == 0 || destination.AvailableVolume == 0) continue;
                    var rejected = new HashSet<ItemType>();
                    bool inserted;
                    do
                    {
                        inserted = false;
                        for (var i = 0; i < unplaced.Count && !deadline.Expired; i++)
                        {
                            var pending = unplaced[i];
                            if (pending.Count == 0 || !destination.TryFind(pending.Item, trial, out var slot)) continue;
                            destination.Place(pending.Item, slot);
                            unplaced[i] = (pending.Item, pending.Count - 1);
                            solution.Count++;
                            solution.Volume += pending.Item.Size.Volume;
                            inserted = true;
                            break;
                        }
                        if (!inserted && !deadline.Expired)
                            inserted = MoveOne(bins, target, trial, rejected, deadline);
                        if (inserted)
                        {
                            rejected.Clear();
                            changed = true;
                        }
                    } while (inserted && destination.AvailableVolume > 0 && !deadline.Expired);
                }
            } while (changed && !deadline.Expired);
        }

        private static bool MoveOne(List<Bin> bins, int target, int trial, HashSet<ItemType> rejected, Deadline deadline)
        {
            var destination = bins[target];
            for (var source = bins.Count - 1; source > target && !deadline.Expired; source--)
            {
                var donor = bins[source];
                for (var i = donor.Box.Items.Count - 1; i >= 0 && !deadline.Expired; i--)
                {
                    var placement = donor.Box.Items[i];
                    var item = placement.Item;
                    if (rejected.Contains(item) || item.Size.Volume > destination.AvailableVolume ||
                        !donor.CanLift(placement)) continue;
                    if (!destination.TryFind(item, trial, out var slot))
                    {
                        rejected.Add(item);
                        continue;
                    }
                    donor.Lift(i);
                    destination.Place(item, slot);
                    return true;
                }
            }
            return false;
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
            if (candidate.Capacity != best.Capacity) return candidate.Capacity < best.Capacity;
            for (var i = 0; i < candidate.Boxes.Count; i++)
            {
                var fill = candidate.Boxes[i].Fill.CompareTo(best.Boxes[i].Fill);
                if (fill != 0) return fill > 0;
            }
            return false;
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
            private readonly SortedDictionary<int, SupportLayer> layers = new SortedDictionary<int, SupportLayer>();
            private readonly Func<bool> expired;
            public readonly PackedBox Box;
            public long AvailableVolume => Box.Type.Inner.Volume - Box.Volume;

            public Bin(ContainerType type, Deadline deadline)
            {
                Box = new PackedBox(type);
                expired = () => deadline.Expired;
                Expose(0, new Cuboid(0, 0, 0, type.Inner));
            }

            public bool TryFind(ItemType item, int trial, out Cuboid best)
            {
                best = default;
                if (AvailableVolume < item.Size.Volume) return false;
                var bestScore = double.PositiveInfinity;
                var mode = trial % 5;
                foreach (var layer in layers.Values)
                {
                    if (layer.Z >= Box.Type.Inner.Z) break;
                    if (mode == 0 && !double.IsPositiveInfinity(bestScore)) break;
                    var spaces = layer.Spaces(expired);
                    if (expired()) return false;
                    foreach (var space in spaces)
                    {
                        foreach (var size in item.Rotations)
                        {
                            if (!space.Fits(size)) continue;
                            var score = Score(space, size, mode);
                            if (score >= bestScore) continue;
                            bestScore = score;
                            var x = (trial & 1) == 0 ? space.X : space.Right - size.X;
                            var y = (trial & 2) == 0 ? space.Y : space.Back - size.Y;
                            best = new Cuboid(x, y, space.Z, size);
                        }
                    }
                }
                return !double.IsPositiveInfinity(bestScore);
            }

            private double Score(Cuboid space, Size3 size, int mode)
            {
                var room = Box.Type.Inner;
                var spareX = space.Size.X - size.X;
                var spareY = space.Size.Y - size.Y;
                var floorWaste = (double)(space.Size.Footprint - size.Footprint) / room.Footprint;
                var edge = (double)Math.Min(spareX, spareY) / room.Longest;
                // Prefer a repeatable orientation when packing many identical items.
                var grid = (long)(space.Size.X / size.X) * (space.Size.Y / size.Y) * (space.Size.Z / size.Z);
                var gridWaste = 1 - (double)grid * size.Volume / space.Size.Volume;
                switch (mode)
                {
                    case 0: return space.Z + gridWaste * 0.7 + edge * 0.2 + floorWaste * 0.05;
                    case 1: return space.Z + floorWaste * 0.5 + edge * 0.4;
                    case 2: return space.Z + size.Z + gridWaste * 0.65 + edge * 0.2;
                    case 3: return (double)space.Z / room.Z * 0.3 + edge + floorWaste * 0.2;
                    default: return (double)space.Z / room.Z + gridWaste * 0.4 + edge * 0.3;
                }
            }

            public void Place(ItemType item, Cuboid bounds)
            {
                Cover(bounds.Z, bounds);
                Expose(bounds.Top, bounds);
                Box.Add(item, bounds);
            }

            public bool CanLift(Placement item) =>
                layers.TryGetValue(item.Bounds.Top, out var layer) && layer.Covers(item.Bounds);

            public void Lift(int index)
            {
                var bounds = Box.Items[index].Bounds;
                Cover(bounds.Top, bounds);
                Expose(bounds.Z, bounds);
                Box.RemoveAt(index);
            }

            private void Expose(int z, Cuboid bounds)
            {
                if (!layers.TryGetValue(z, out var layer))
                {
                    layer = new SupportLayer(z, Box.Type.Inner.Z);
                    layers.Add(z, layer);
                }
                layer.Expose(bounds);
            }

            private void Cover(int z, Cuboid bounds)
            {
                var layer = layers[z];
                layer.Cover(bounds);
                if (layer.Empty) layers.Remove(z);
            }
        }
    }
}
