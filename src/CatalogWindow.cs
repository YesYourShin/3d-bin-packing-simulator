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
        private readonly TextBox quantity = Field("1");
        private readonly Button save = ButtonFor("물건 등록");
        private readonly Button edit = ButtonFor("선택 수정");
        private readonly Button remove = ButtonFor("선택 삭제");
        private readonly Button stopEditing = ButtonFor("수정 취소");
        private readonly Button add = ButtonFor("선택한 물건을 짐에 추가", true);
        private readonly TextBlock status = Text("", 12, Muted, false, true);
        private CatalogItem editing;

        public CatalogWindow(Window owner, List<CatalogItem> items, Action<CatalogItem[], int> addToPacking)
        {
            Owner = owner;
            this.addToPacking = addToPacking;
            catalog = new ObservableCollection<CatalogItem>(items);
            Title = "물건 목록";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Width = 660;
            Height = 495;
            MinWidth = 600;
            MinHeight = 420;
            Background = BackgroundColor;
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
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
            status.Text = catalog.Count == 0 ? "아래 입력칸에 이름과 치수를 입력해 첫 물건을 등록하세요." : "";
        }

        private UIElement BuildLayout()
        {
            var root = new DockPanel { Margin = new Thickness(15), LastChildFill = true };
            var heading = Text("물건 목록", 21, Ink, true);
            heading.Margin = new Thickness(0, 0, 0, 9);
            DockPanel.SetDock(heading, Dock.Top);
            root.Children.Add(heading);

            var footer = new StackPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);
            var editor = new DockPanel { LastChildFill = true };
            var editorActions = Horizontal();
            editorActions.VerticalAlignment = VerticalAlignment.Bottom;
            editorActions.Children.Add(save);
            stopEditing.Margin = new Thickness(5, 0, 0, 0);
            editorActions.Children.Add(stopEditing);
            DockPanel.SetDock(editorActions, Dock.Right);
            editor.Children.Add(editorActions);
            var fields = new Grid();
            fields.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < 3; i++)
                fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            AddField(fields, name, "물건 이름", 0);
            AddField(fields, width, "가로 mm", 1);
            AddField(fields, depth, "세로 mm", 2);
            AddField(fields, height, "높이 mm", 3);
            editor.Children.Add(fields);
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
            AutomationProperties.SetName(quantity, "선택한 물건 각각의 추가 수량");
            picker.Children.Add(quantity);
            add.ToolTip = "여러 물건을 선택하면 각 물건에 같은 수량이 적용됩니다.";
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
            AutomationProperties.SetName(table, "등록한 물건");
            table.Columns.Add(Column("이름", nameof(CatalogItem.Name), new DataGridLength(1, DataGridLengthUnitType.Star), readOnly: true));
            table.Columns.Add(Column("가로 mm", nameof(CatalogItem.X), new DataGridLength(82), readOnly: true));
            table.Columns.Add(Column("세로 mm", nameof(CatalogItem.Y), new DataGridLength(82), readOnly: true));
            table.Columns.Add(Column("높이 mm", nameof(CatalogItem.Z), new DataGridLength(82), readOnly: true));
            listing.Children.Add(table);
            root.Children.Add(Card(listing));
            return root;
        }

        private void SaveItem()
        {
            CatalogItem item;
            try { item = CatalogItem.Create(name.Text, width.Text, depth.Text, height.Text); }
            catch (ArgumentException error) { status.Text = error.Message; return; }
            if (catalog.Any(existing => existing != editing && existing.Matches(item)))
            {
                status.Text = "이름과 치수가 같은 물건이 이미 등록되어 있습니다.";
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
            status.Text = $"물건 {selected.Length:N0}종을 목록에서 삭제했습니다.";
        }

        private void AddSelection()
        {
            var selected = table.SelectedItems.Cast<CatalogItem>().ToArray();
            if (selected.Length == 0) return;
            try
            {
                var count = InputRow.ParseQuantity(quantity.Text);
                addToPacking(selected, count);
                status.Text = $"{selected.Length:N0}종, 총 {(long)selected.Length * count:N0}개를 담길 짐에 추가했습니다.";
            }
            catch (ArgumentException error) { status.Text = error.Message; }
        }

        private bool TrySave(List<CatalogItem> items)
        {
            try
            {
                CatalogStore.Save(items);
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            status.Text = "물건 목록을 저장하지 못했습니다.";
            return false;
        }

        private void UpdateActions()
        {
            var count = table.SelectedItems.Count;
            edit.IsEnabled = count == 1;
            remove.IsEnabled = add.IsEnabled = count > 0;
        }

        private void ResetForm()
        {
            editing = null;
            name.Clear();
            width.Clear();
            depth.Clear();
            height.Clear();
            save.Content = "물건 등록";
            stopEditing.Visibility = Visibility.Collapsed;
        }

        private static TextBox Field(string value = "") => new TextBox
        {
            Text = value, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(4, 0, 4, 0)
        };

        private static void AddField(Grid fields, TextBox input, string label, int column)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            panel.Children.Add(Text(label, 12, Muted));
            input.Margin = new Thickness(0, 3, 0, 0);
            AutomationProperties.SetName(input, label);
            panel.Children.Add(input);
            Grid.SetColumn(panel, column);
            fields.Children.Add(panel);
        }
    }
}
