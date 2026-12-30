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

        public string X => Size3.Mm(width);
        public string Y => Size3.Mm(depth);
        public string Z => Size3.Mm(height);
        public Size3 Size => new Size3(width, depth, height);

        private CatalogItem(string name, Size3 size)
        {
            Name = name;
            width = size.X;
            depth = size.Y;
            height = size.Z;
        }

        public static CatalogItem Create(string name, string x, string y, string z)
        {
            var item = new InputRow(name, x, y, z, "1").AsItem(0);
            return new CatalogItem(item.Name, item.Size);
        }

        public bool Matches(CatalogItem other) =>
            string.Equals(Name, other.Name, StringComparison.Ordinal) && Size.Equals(other.Size);

        public InputRow ToInputRow(int count) => new InputRow(Name, X, Y, Z, count.ToString());

        public bool IsValid => !string.IsNullOrWhiteSpace(Name) &&
            width > 0 && depth > 0 && height > 0 && Size.Longest <= 1000000;
    }

    internal static class CatalogStore
    {
        private static string FilePath => Path.ChangeExtension(InputData.FilePath, "catalog.json");

        public static List<CatalogItem> Load()
        {
            try
            {
                using (var stream = File.OpenRead(FilePath))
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

        public static void Save(List<CatalogItem> items) => InputData.WriteJson(FilePath, items);
    }
}
