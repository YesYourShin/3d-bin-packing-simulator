using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace BinPacking
{
    [DataContract]
    internal sealed class InputRow : INotifyPropertyChanged
    {
        private string x, y, z, wall, quantity;
        private bool isPreviewHighlighted;
        [DataMember] public string Name { get; set; }
        [DataMember] public string X { get => x; set { x = value; NotifyInner(); } }
        [DataMember] public string Y { get => y; set { y = value; NotifyInner(); } }
        [DataMember] public string Z { get => z; set { z = value; NotifyInner(); } }
        [DataMember] public string Wall { get => wall; set { wall = value; NotifyInner(); } }
        [DataMember]
        public string Quantity
        {
            get => quantity;
            set
            {
                if (quantity == value) return;
                quantity = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Quantity)));
            }
        }

        public string Inner
        {
            get
            {
                try
                {
                    var size = ReadSize();
                    var thickness = Dimension(Wall, true);
                    if (Math.Min(size.X, Math.Min(size.Y, size.Z)) <= 2L * thickness) return "—";
                    return new Size3(size.X - 2 * thickness, size.Y - 2 * thickness, size.Z - 2 * thickness).ToString();
                }
                catch (ArgumentException) { return "—"; }
            }
        }

        public bool IsPreviewHighlighted
        {
            get => isPreviewHighlighted;
            set
            {
                if (isPreviewHighlighted == value) return;
                isPreviewHighlighted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPreviewHighlighted)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void NotifyInner() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Inner)));

        public InputRow() { }
        public InputRow(string name, string x, string y, string z, string quantity, string wall = "0")
        {
            Name = name; X = x; Y = y; Z = z; Quantity = quantity; Wall = wall;
        }

        public ContainerType AsContainer() => new ContainerType(ReadName(), ReadSize(), Dimension(Wall, true), ParseQuantity(Quantity));
        public ItemType AsItem(int index) => new ItemType(ReadName(), ReadSize(), ParseQuantity(Quantity), index);

        private string ReadName()
        {
            if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("이름을 입력하세요.");
            return Name.Trim();
        }

        public static int ParseQuantity(string text)
        {
            if (!int.TryParse(text, out var count) || count < 1)
                throw new ArgumentException("수량은 1 이상의 정수로 입력하세요.");
            return count;
        }

        public bool TryGetMatchingQuantity(string name, Size3 size, int? thickness, out int count)
        {
            count = 0;
            if (!string.Equals(Name?.Trim(), name, StringComparison.Ordinal)) return false;
            if (!int.TryParse(Quantity, out var quantity) || quantity < 1) return false;
            try
            {
                if (!ReadSize().Equals(size)) return false;
                if (thickness.HasValue && Dimension(Wall, true) != thickness.Value) return false;
                count = quantity;
                return true;
            }
            catch (ArgumentException) { return false; }
        }

        private Size3 ReadSize() => new Size3(Dimension(X), Dimension(Y), Dimension(Z));

        private static int Dimension(string text, bool thickness = false)
        {
            var minimum = thickness ? 0 : 0.1m;
            var style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
            var parsed = decimal.TryParse(text, style, CultureInfo.CurrentCulture, out var value) ||
                decimal.TryParse(text, style, CultureInfo.InvariantCulture, out value);
            if (!parsed || value < minimum || value > 100000 || value * 10 != decimal.Truncate(value * 10))
                throw new ArgumentException("치수와 두께는 mm 단위로 소수점 한 자리까지 입력하세요. 치수는 0보다 커야 합니다.");
            return (int)(value * 10);
        }
    }

    [DataContract]
    internal sealed class InputData
    {
        [DataMember] public List<InputRow> Containers { get; set; } = new List<InputRow>();
        [DataMember] public List<InputRow> Items { get; set; } = new List<InputRow>();

        internal static string FilePath
        {
            get
            {
                var overridePath = Environment.GetEnvironmentVariable("BIN_PACKING_DATA_PATH");
                return string.IsNullOrWhiteSpace(overridePath) ?
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "BinPackingSimulator", "inputs.json") : overridePath;
            }
        }

        public static InputData Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return Example();
                using (var stream = File.OpenRead(FilePath))
                {
                    var data = (InputData)new DataContractJsonSerializer(typeof(InputData)).ReadObject(stream);
                    return data?.Items != null && data.Containers != null ? data : Example();
                }
            }
            catch (IOException) { return Example(); }
            catch (UnauthorizedAccessException) { return Example(); }
            catch (SerializationException) { return Example(); }
        }

        public void Save() => WriteJson(FilePath, this);

        internal static void WriteJson<T>(string path, T data)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                    new DataContractJsonSerializer(typeof(T)).WriteObject(stream, data);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public static InputData Example() => new InputData
        {
            Containers = new List<InputRow>
            {
                new InputRow("대형 박스", "500", "365", "330", "2", "5"),
                new InputRow("소형 박스", "340", "260", "235", "2", "5")
            },
            Items = new List<InputRow>
            {
                new InputRow("책 묶음", "235", "160", "68", "8"),
                new InputRow("수납 케이스", "170", "112", "78", "10"),
                new InputRow("소품 상자", "92", "85", "65", "12"),
                new InputRow("신발 상자", "305", "198", "112", "3")
            }
        };
    }
}
