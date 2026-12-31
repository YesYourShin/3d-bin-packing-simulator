using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BinPacking
{
    internal readonly struct Size3
    {
        public readonly int X, Y, Z;
        public Size3(int x, int y, int z) { X = x; Y = y; Z = z; }
        public long Volume => (long)X * Y * Z;
        public long Footprint => (long)X * Y;
        public int Longest => Math.Max(X, Math.Max(Y, Z));
        public override string ToString() => $"{Mm(X)} × {Mm(Y)} × {Mm(Z)}";
        public static string Mm(int value) => (value / 10m).ToString("0.#");

        public Size3[] Rotations()
        {
            var rotations = new[] {
                new Size3(X, Y, Z), new Size3(Y, X, Z), new Size3(X, Z, Y),
                new Size3(Z, X, Y), new Size3(Y, Z, X), new Size3(Z, Y, X)
            };
            return rotations.Distinct().ToArray();
        }
    }

    internal readonly struct Cuboid
    {
        public readonly int X, Y, Z;
        public readonly Size3 Size;
        public Cuboid(int x, int y, int z, Size3 size) { X = x; Y = y; Z = z; Size = size; }
        public int Right => X + Size.X;
        public int Back => Y + Size.Y;
        public int Top => Z + Size.Z;
        public bool Fits(Size3 size) => size.X <= Size.X && size.Y <= Size.Y && size.Z <= Size.Z;
        public bool Contains(Cuboid other) =>
            X <= other.X && Y <= other.Y && Z <= other.Z &&
            Right >= other.Right && Back >= other.Back && Top >= other.Top;
        public bool Intersects(Cuboid other) =>
            X < other.Right && Right > other.X && Y < other.Back &&
            Back > other.Y && Z < other.Top && Top > other.Z;
    }

    internal sealed class ContainerType
    {
        public readonly string Name;
        public readonly Size3 Outer, Inner;
        public readonly int Wall, Quantity;

        public ContainerType(string name, Size3 outer, int wall, int quantity)
        {
            if (wall < 0 || quantity < 1 ||
                Math.Min(outer.X, Math.Min(outer.Y, outer.Z)) <= 2L * wall)
                throw new ArgumentException("박스 수량과 내부 치수가 양수여야 합니다.");
            Name = name;
            Outer = outer;
            Inner = new Size3(outer.X - 2 * wall, outer.Y - 2 * wall, outer.Z - 2 * wall);
            Wall = wall;
            Quantity = quantity;
        }
    }

    internal sealed class ItemType
    {
        public readonly string Name;
        public readonly Size3 Size;
        public readonly Size3[] Rotations;
        public readonly int Quantity, Index;

        public ItemType(string name, Size3 size, int quantity, int index)
        {
            Name = name;
            Size = size;
            Rotations = size.Rotations();
            Quantity = quantity;
            Index = index;
        }
    }

    internal sealed class Placement
    {
        public readonly ItemType Item;
        public readonly Cuboid Bounds;
        public Placement(ItemType item, Cuboid bounds) { Item = item; Bounds = bounds; }
    }

    internal sealed class PackedBox
    {
        public readonly ContainerType Type;
        public readonly List<Placement> Items = new List<Placement>();
        public long Volume { get; private set; }
        public double Fill => (double)Volume / Type.Inner.Volume;

        public PackedBox(ContainerType type) { Type = type; }
        public void Add(ItemType item, Cuboid bounds)
        {
            Items.Add(new Placement(item, bounds));
            Volume += bounds.Size.Volume;
        }

        public void RemoveAt(int index)
        {
            Volume -= Items[index].Bounds.Size.Volume;
            Items.RemoveAt(index);
        }
    }

    internal sealed class Solution
    {
        public List<PackedBox> Boxes = new List<PackedBox>();
        public long Count, Total;
        public decimal Volume, Capacity;
        public bool CountCertified, BoxesCertified, TimedOut;
        public int Trials;
        public TimeSpan Elapsed;
        public double Fill => Capacity == 0 ? 0 : (double)(Volume / Capacity);
    }
}
