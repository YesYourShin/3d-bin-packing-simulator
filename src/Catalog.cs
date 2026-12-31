using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace BinPacking
{
    [DataContract]
    internal sealed class CatalogItem
    {
        [DataMember] public string Name { get; private set; }
        [DataMember] private int width, depth, height;
        [DataMember(EmitDefaultValue = false)] public int Wall { get; private set; }

        public string X => Size3.Mm(width);
        public string Y => Size3.Mm(depth);
        public string Z => Size3.Mm(height);
        public string Thickness => Size3.Mm(Wall);
        public string Inner => new Size3(width - 2 * Wall, depth - 2 * Wall, height - 2 * Wall).ToString();
        public Size3 Size => new Size3(width, depth, height);

        private CatalogItem(string name, Size3 size, int wall = 0)
        {
            Name = name;
            width = size.X;
            depth = size.Y;
            height = size.Z;
            Wall = wall;
        }

        public static CatalogItem Create(string name, string x, string y, string z, string wall = null)
        {
            var row = new InputRow(name, x, y, z, "1", wall ?? "0");
            if (wall != null)
            {
                var box = row.AsContainer();
                return new CatalogItem(box.Name, box.Outer, box.Wall);
            }
            var item = row.AsItem(0);
            return new CatalogItem(item.Name, item.Size);
        }

        public bool Matches(CatalogItem other) =>
            string.Equals(Name, other.Name, StringComparison.Ordinal) && Size.Equals(other.Size) && Wall == other.Wall;

        public InputRow ToInputRow(int count) => new InputRow(Name, X, Y, Z, count.ToString(), Thickness);

        public bool IsValid => !string.IsNullOrWhiteSpace(Name) &&
            Wall >= 0 && Math.Min(width, Math.Min(depth, height)) > 2L * Wall && Size.Longest <= 1000000;
    }

    internal static class CatalogStore
    {
        private static string FilePath(bool isContainer) =>
            Path.ChangeExtension(InputData.FilePath, isContainer ? "boxes.catalog.json" : "catalog.json");

        public static List<CatalogItem> Load(bool isContainer)
        {
            try
            {
                using (var stream = File.OpenRead(FilePath(isContainer)))
                {
                    var items = (List<CatalogItem>)new DataContractJsonSerializer(typeof(List<CatalogItem>)).ReadObject(stream);
                    if (items == null || items.Any(item => item == null || !item.IsValid))
                        throw new SerializationException("물건 목록의 데이터가 올바르지 않습니다.");
                    return items;
                }
            }
            catch (FileNotFoundException) { return new List<CatalogItem>(); }
            catch (DirectoryNotFoundException) { return new List<CatalogItem>(); }
        }

        public static void Save(bool isContainer, List<CatalogItem> items) =>
            InputData.WriteJson(FilePath(isContainer), items);
    }
}
