using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static BinPacking.MainWindow;

namespace BinPacking
{
    internal sealed class CatalogWindow : Window
    {
        private readonly ObservableCollection<CatalogItem> catalog;
        private readonly Action<CatalogItem[], int> addToPacking;
        private readonly bool isContainer;
        private string EntryName => isContainer ? "박스" : "물건";
        private string Destination => isContainer ? "담을 박스" : "담길 짐";
        private readonly DataGrid table = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
            RowHeight = 31, ColumnHeaderHeight = 31, Background = Surface, AlternatingRowBackground = BackgroundColor,
            BorderBrush = Rule, BorderThickness = new Thickness(1), Foreground = Ink
        };
        private readonly TextBox name = Field();
        private readonly TextBox width = Field();
        private readonly TextBox depth = Field();
        private readonly TextBox height = Field();
        private readonly TextBox thickness = Field("5");
        private readonly TextBox quantity = Field("1");
        private readonly Button save = ButtonFor("");
        private readonly Button edit = ButtonFor("선택 수정");
        private readonly Button remove = ButtonFor("선택 삭제");
        private readonly Button stopEditing = ButtonFor("수정 취소");
        private readonly Button add = ButtonFor("", true);
        private readonly TextBlock status = Text("", 12, Muted, false, true);
        private CatalogItem editing;

        public CatalogWindow(Window owner, bool isContainer, List<CatalogItem> items, Action<CatalogItem[], int> addToPacking)
        {
            Owner = owner;
            this.isContainer = isContainer;
            this.addToPacking = addToPacking;
            catalog = new ObservableCollection<CatalogItem>(items);
            Title = $"{EntryName} 목록";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Width = isContainer ? 750 : 660;
            Height = 495;
            MinWidth = isContainer ? 680 : 600;
            MinHeight = 420;
            Background = BackgroundColor;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            add.Content = $"{Destination}에 추가";
            Content = BuildLayout();

            table.ItemsSource = catalog;
            table.SelectionChanged += (sender, args) => UpdateActions();
            save.Click += (sender, args) => SaveItem();
            edit.Click += (sender, args) => EditSelection();
            remove.Click += (sender, args) => RemoveSelection();
            stopEditing.Click += (sender, args) => ResetForm();
            add.Click += (sender, args) => AddSelection();
            UpdateActions();
            ResetForm();
            status.Text = catalog.Count == 0 ? $"아래 입력칸에 이름과 치수를 입력해 {EntryName} 목록을 만드세요." : "";
        }

        private UIElement BuildLayout()
        {
            var root = new DockPanel { Margin = new Thickness(15), LastChildFill = true };
            var heading = Text(Title, 21, Ink, true);
            heading.Margin = new Thickness(0, 0, 0, 9);
            DockPanel.SetDock(heading, Dock.Top);
            root.Children.Add(heading);

            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            var editor = new StackPanel();
            var editorActions = Horizontal();
            editorActions.HorizontalAlignment = HorizontalAlignment.Right;
            editorActions.Margin = new Thickness(0, 7, 0, 0);
            editorActions.Children.Add(save);
            stopEditing.Margin = new Thickness(5, 0, 0, 0);
            editorActions.Children.Add(stopEditing);
            var fields = new Grid();
            fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            for (var i = 0; i < (isContainer ? 4 : 3); i++)
                fields.ColumnDefinitions.Add(new ColumnDefinition());
            var dimensionPrefix = isContainer ? "외부 " : "";
            AddField(fields, name, $"{EntryName} 이름", 0);
            AddField(fields, width, $"{dimensionPrefix}가로 mm", 1);
            AddField(fields, depth, $"{dimensionPrefix}세로 mm", 2);
            AddField(fields, height, $"{dimensionPrefix}높이 mm", 3);
            if (isContainer) AddField(fields, thickness, "두께 mm", 4);
            editor.Children.Add(fields);
            editor.Children.Add(editorActions);
            var form = Card(editor);
            form.Margin = new Thickness(0, 9, 0, 9);
            footer.Children.Add(form);

            var bottom = new DockPanel { LastChildFill = true };
            var close = ButtonFor("닫기");
            close.Click += (sender, args) => Close();
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            var picker = Horizontal();
            var quantityLabel = Text("추가 수량", 12, Ink, true);
            quantityLabel.VerticalAlignment = VerticalAlignment.Center;
            picker.Children.Add(quantityLabel);
            quantity.Width = 55;
            quantity.Margin = new Thickness(7, 0, 7, 0);
            quantity.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(quantity, $"선택한 {EntryName} 각각의 추가 수량");
            picker.Children.Add(quantity);
            ToolTipService.SetShowOnDisabled(add, true);
            picker.Children.Add(add);
            bottom.Children.Add(picker);
            footer.Children.Add(bottom);
            status.Margin = new Thickness(0, 7, 0, 0);
            status.MinHeight = 18;
            footer.Children.Add(status);

            var listing = new DockPanel { LastChildFill = true };
            var listActions = Horizontal();
            listActions.HorizontalAlignment = HorizontalAlignment.Right;
            listActions.Margin = new Thickness(0, 0, 0, 6);
            remove.Margin = new Thickness(5, 0, 0, 0);
            listActions.Children.Add(edit);
            listActions.Children.Add(remove);
            DockPanel.SetDock(listActions, Dock.Top);
            listing.Children.Add(listActions);
            AutomationProperties.SetName(table, $"등록한 {EntryName}");
            table.Columns.Add(Column("이름", nameof(CatalogItem.Name), new DataGridLength(1, DataGridLengthUnitType.Star), readOnly: true));
            table.Columns.Add(Column($"{dimensionPrefix}가로 mm", nameof(CatalogItem.X), new DataGridLength(86), readOnly: true));
            table.Columns.Add(Column($"{dimensionPrefix}세로 mm", nameof(CatalogItem.Y), new DataGridLength(86), readOnly: true));
            table.Columns.Add(Column($"{dimensionPrefix}높이 mm", nameof(CatalogItem.Z), new DataGridLength(86), readOnly: true));
            if (isContainer)
            {
                table.Columns.Add(Column("두께 mm", nameof(CatalogItem.Thickness), new DataGridLength(68), readOnly: true));
                table.Columns.Add(Column("내부 치수 mm", nameof(CatalogItem.Inner), new DataGridLength(140), readOnly: true));
            }
            listing.Children.Add(table);
            root.Children.Add(Card(listing));
            return root;
        }

        private void SaveItem()
        {
            CatalogItem item;
            try { item = CatalogItem.Create(name.Text, width.Text, depth.Text, height.Text, isContainer ? thickness.Text : null); }
            catch (ArgumentException error) { status.Text = error.Message; return; }
            if (catalog.Any(existing => existing != editing && existing.Matches(item)))
            {
                status.Text = $"같은 {EntryName}이 이미 등록되어 있습니다.";
                return;
            }

            var index = editing == null ? catalog.Count : catalog.IndexOf(editing);
            var updated = catalog.ToList();
            if (editing == null) updated.Add(item);
            else updated[index] = item;
            if (!TrySave(updated)) return;

            if (editing == null) catalog.Add(item);
            else catalog[index] = item;
            status.Text = $"{item.Name}을(를) 목록에 저장했습니다.";
            ResetForm();
            table.SelectedItem = item;
            table.ScrollIntoView(item);
        }

        private void EditSelection()
        {
            if (table.SelectedItems.Count != 1) return;
            editing = (CatalogItem)table.SelectedItem;
            name.Text = editing.Name;
            width.Text = editing.X;
            depth.Text = editing.Y;
            height.Text = editing.Z;
            thickness.Text = editing.Thickness;
            save.Content = "변경 저장";
            stopEditing.Visibility = Visibility.Visible;
            name.Focus();
        }

        private void RemoveSelection()
        {
            var selected = table.SelectedItems.Cast<CatalogItem>().ToArray();
            if (selected.Length == 0) return;
            var updated = catalog.Except(selected).ToList();
            if (!TrySave(updated)) return;
            foreach (var item in selected) catalog.Remove(item);
            if (selected.Contains(editing)) ResetForm();
            status.Text = $"{EntryName} {selected.Length:N0}종을 목록에서 삭제했습니다.";
        }

        private void AddSelection()
        {
            var selected = table.SelectedItems.Cast<CatalogItem>().ToArray();
            if (selected.Length == 0) return;
            try
            {
                var count = InputRow.ParseQuantity(quantity.Text);
                var total = (long)selected.Length * count;
                if (isContainer)
                {
                    var amount = selected.Length == 1 ? $"‘{selected[0].Name}’ {count:N0}개를" :
                        $"박스 {selected.Length:N0}종을 각각 {count:N0}개씩 (총 {total:N0}개)";
                    if (MessageBox.Show(this, $"{amount} 담을 박스에 추가할까요?",
                        "박스 추가 확인", MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) != MessageBoxResult.Yes)
                        return;
                }

                addToPacking(selected, count);
                status.Text = $"{selected.Length:N0}종, 총 {total:N0}개를 {Destination}에 추가했습니다.";
                if (isContainer)
                    MessageBox.Show(this, status.Text, "박스 추가 완료", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (ArgumentException error) { status.Text = error.Message; }
        }

        private bool TrySave(List<CatalogItem> items)
        {
            try
            {
                CatalogStore.Save(isContainer, items);
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            status.Text = $"{EntryName} 목록을 저장하지 못했습니다.";
            return false;
        }

        private void UpdateActions()
        {
            var count = table.SelectedItems.Count;
            edit.IsEnabled = count == 1;
            remove.IsEnabled = add.IsEnabled = count > 0;
            add.ToolTip = count == 0 ? "목록에서 추가할 항목을 선택하세요." :
                "여러 항목을 선택하면 각각에 같은 수량이 적용됩니다.";
        }

        private void ResetForm()
        {
            editing = null;
            name.Clear();
            width.Clear();
            depth.Clear();
            height.Clear();
            thickness.Text = "5";
            save.Content = $"{EntryName} 등록";
            stopEditing.Visibility = Visibility.Collapsed;
        }

        private static TextBox Field(string value = "") => new TextBox
        {
            Text = value, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(4, 0, 4, 0)
        };

        private static void AddField(Grid fields, TextBox input, string label, int column)
        {
            var gap = column == fields.ColumnDefinitions.Count - 1 ? 0 : 8;
            var caption = Text(label, 12, Muted, wrap: true);
            caption.TextTrimming = TextTrimming.None;
            caption.VerticalAlignment = VerticalAlignment.Bottom;
            caption.Margin = new Thickness(0, 0, gap, 0);
            Grid.SetColumn(caption, column);
            fields.Children.Add(caption);

            input.Margin = new Thickness(0, 3, gap, 0);
            AutomationProperties.SetName(input, label);
            Grid.SetRow(input, 1);
            Grid.SetColumn(input, column);
            fields.Children.Add(input);
        }
    }
}
