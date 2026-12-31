using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BinPacking
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            application.Run(new MainWindow());
        }
    }

    internal sealed class MainWindow : Window
    {
        internal const int PreviewPageSize = 4000;
        internal static readonly Brush Surface = Paint("#FFFFFF");
        internal static readonly Brush BackgroundColor = Paint("#F0F3F6");
        internal static readonly Brush Ink = Paint("#172839");
        internal static readonly Brush Muted = Paint("#4E6277");
        internal static readonly Brush Rule = Paint("#D7E0E8");
        private static readonly Brush Accent = Paint("#08675B");
        private static readonly Brush AccentTint = Paint("#E4F3EF");
        private static readonly Brush ViewInk = Paint("#D7E7F7");
        private static readonly Brush BoxHighlight = Paint("#CFE3FC");
        private static readonly Brush ItemHighlight = Paint("#C7EEE0");
        private const string InspectHint = "짐을 왼쪽 클릭하면 해당 행, 배치 치수와 위치를 확인할 수 있습니다.";
        private readonly ObservableCollection<InputRow> containerRows;
        private readonly ObservableCollection<InputRow> itemRows;
        private readonly PackingViewport scene = new PackingViewport();
        private readonly ComboBox boxPicker = new ComboBox { MinWidth = 136, MaxWidth = 300, Height = 31 };
        private readonly TextBlock dimensions = Text("", 12, ViewInk, false, true);
        private readonly TextBlock status = Text("입력을 확인한 뒤 시뮬레이션을 실행하세요.", 12, Muted, false, true);
        private readonly TextBlock count = Text("—", 22, Ink, true);
        private readonly TextBlock boxes = Text("—", 22, Ink, true);
        private readonly TextBlock utilization = Text("—", 22, Ink, true);
        private readonly TextBlock displayRange = Text("—", 12, Muted);
        private readonly TextBlock inspected = Text(InspectHint, 12, Muted, false, true);
        private readonly TextBlock leftovers = Text("—", 12, Muted, false, true);
        private readonly WrapPanel legend = new WrapPanel();
        private readonly Slider steps = new Slider { Minimum = 0, Maximum = 1, TickFrequency = 1, IsSnapToTickEnabled = true };
        private readonly CheckBox thorough = new CheckBox { Content = "정밀 탐색", VerticalAlignment = VerticalAlignment.Center };
        private readonly Button run = ButtonFor("시뮬레이션", true);
        private readonly Button cancel = ButtonFor("중지");
        private readonly Button backPage = ButtonFor("이전");
        private readonly Button nextPage = ButtonFor("다음");
        private DataGrid containersGrid, itemsGrid;
        private StackPanel editors;
        private CancellationTokenSource running;
        private PackedBox selected;
        private readonly Dictionary<ContainerType, InputRow> resultBoxRows = new Dictionary<ContainerType, InputRow>();
        private InputRow[] resultItemRows = Array.Empty<InputRow>();
        private InputRow highlightedBox, highlightedItem;
        private int pageStart;
        private bool updatingSteps;
        private bool closing;

        public MainWindow()
        {
            Title = "3D 박스 적재 시뮬레이터";
            Width = 1390;
            Height = 870;
            MinWidth = 1080;
            MinHeight = 690;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BackgroundColor;
            FontFamily = new FontFamily("Malgun Gothic, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var data = InputData.Load();
            containerRows = new ObservableCollection<InputRow>(data.Containers);
            itemRows = new ObservableCollection<InputRow>(data.Items);
            Content = BuildLayout();

            run.Click += async (sender, args) => await RunSimulation();
            cancel.Click += (sender, args) => running?.Cancel();
            boxPicker.SelectionChanged += (sender, args) => SelectBox((boxPicker.SelectedItem as BoxChoice)?.Box);
            boxPicker.DisplayMemberPath = nameof(BoxChoice.Label);
            steps.ValueChanged += (sender, args) => { if (!updatingSteps) UpdatePreview(); };
            backPage.Click += (sender, args) => ChangePage(-PreviewPageSize);
            nextPage.Click += (sender, args) => ChangePage(PreviewPageSize);
            scene.ItemClicked += InspectPlacement;
            Closing += (sender, args) =>
            {
                closing = true;
                running?.Cancel();
                if (running == null)
                {
                    CommitEdits();
                    SaveInputs();
                }
            };
            SelectBox(null);
        }

        private UIElement BuildLayout()
        {
            var root = new Grid { Margin = new Thickness(22, 16, 22, 11) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 13), LastChildFill = true };
            var actionBar = Horizontal();
            thorough.ToolTip = "최대 약 7초 동안 더 많은 배치 순서를 탐색합니다.";
            thorough.Margin = new Thickness(0, 0, 12, 0);
            actionBar.Children.Add(thorough);
            actionBar.Children.Add(run);
            cancel.Visibility = Visibility.Collapsed;
            cancel.Margin = new Thickness(7, 0, 0, 0);
            actionBar.Children.Add(cancel);
            DockPanel.SetDock(actionBar, Dock.Right);
            header.Children.Add(actionBar);
            header.Children.Add(Text("3D 박스 적재 시뮬레이터", 26, Ink, true));
            root.Children.Add(header);

            var workspace = new Grid();
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(550) });
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            workspace.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(workspace, 1);
            root.Children.Add(workspace);

            editors = new StackPanel();
            editors.Children.Add(BuildEditor(true));
            editors.Children.Add(BuildEditor(false));
            var sample = ButtonFor("예제 불러오기");
            sample.Click += (sender, args) => ReplaceWithExample();
            sample.HorizontalAlignment = HorizontalAlignment.Left;
            editors.Children.Add(sample);
            var inputScroll = new ScrollViewer
            {
                Content = editors, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            workspace.Children.Add(inputScroll);

            var results = BuildResults();
            Grid.SetColumn(results, 2);
            workspace.Children.Add(results);
            status.Margin = new Thickness(1, 8, 1, 0);
            Grid.SetRow(status, 2);
            root.Children.Add(status);
            return root;
        }

        private UIElement BuildEditor(bool isContainer)
        {
            var rows = isContainer ? containerRows : itemRows;
            var panel = new StackPanel();
            var title = new DockPanel { LastChildFill = true };
            var actions = Horizontal();
            DockPanel.SetDock(actions, Dock.Right);
            var add = ButtonFor("+ 추가");
            var remove = ButtonFor("선택 삭제");
            var catalog = ButtonFor(isContainer ? "박스 목록" : "물건 목록");
            catalog.Margin = new Thickness(0, 0, 6, 0);
            catalog.Click += (sender, args) => OpenCatalog(isContainer);
            actions.Children.Add(catalog);
            remove.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(add);
            actions.Children.Add(remove);
            title.Children.Add(actions);
            var label = Text(isContainer ? "담을 박스" : "담길 짐", 17, Ink, true);
            label.VerticalAlignment = VerticalAlignment.Center;
            title.Children.Add(label);
            panel.Children.Add(title);

            var hint = Text(isContainer
                ? "단위 mm · 내부 각 변 = 외부 치수 − 두께 × 2"
                : "단위 mm · 짐은 90° 단위로 돌려서 배치됩니다.", 12, Muted, false, true);
            hint.Margin = new Thickness(0, 6, 0, 8);
            panel.Children.Add(hint);

            var grid = new DataGrid
            {
                ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = false,
                CanUserDeleteRows = false, CanUserReorderColumns = false, CanUserSortColumns = false,
                CanUserResizeRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Extended, SelectionUnit = DataGridSelectionUnit.FullRow,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = Rule, BorderBrush = Rule, BorderThickness = new Thickness(1),
                Background = Surface, Foreground = Ink, AlternatingRowBackground = Paint("#F3F7FA"),
                CellStyle = PreviewCellStyle(isContainer ? BoxHighlight : ItemHighlight),
                RowHeight = 31, ColumnHeaderHeight = 31, MinHeight = 97,
                MaxHeight = isContainer ? 228 : 283, EnableRowVirtualization = true
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Auto);
            AutomationProperties.SetName(grid, isContainer ? "담을 박스 표" : "담길 짐 표");
            grid.Columns.Add(Column("이름", nameof(InputRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star), 83));
            grid.Columns.Add(Column(isContainer ? "외부 가로" : "가로", nameof(InputRow.X), new DataGridLength(64)));
            grid.Columns.Add(Column(isContainer ? "외부 세로" : "세로", nameof(InputRow.Y), new DataGridLength(64)));
            grid.Columns.Add(Column(isContainer ? "외부 높이" : "높이", nameof(InputRow.Z), new DataGridLength(64)));
            if (isContainer) grid.Columns.Add(Column("두께", nameof(InputRow.Wall), new DataGridLength(46)));
            grid.Columns.Add(Column("개수", nameof(InputRow.Quantity), new DataGridLength(47)));
            if (isContainer) grid.Columns.Add(Column("내부 치수", nameof(InputRow.Inner), new DataGridLength(136), readOnly: true));
            grid.RowEditEnding += (sender, args) => MarkChanged();
            panel.Children.Add(grid);
            if (isContainer) containersGrid = grid;
            else itemsGrid = grid;

            add.Click += (sender, args) =>
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var row = new InputRow(isContainer ? "새 박스" : "새 짐", "", "", "", "1", isContainer ? "5" : "0");
                rows.Add(row);
                grid.SelectedItem = row;
                grid.ScrollIntoView(row);
                grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[0]);
                grid.Focus();
                grid.BeginEdit();
                MarkChanged();
            };
            remove.Click += (sender, args) =>
            {
                var selection = grid.SelectedItems.Cast<InputRow>().ToArray();
                grid.CancelEdit(DataGridEditingUnit.Cell);
                grid.CancelEdit(DataGridEditingUnit.Row);
                foreach (var row in selection) rows.Remove(row);
                if (selection.Length != 0) MarkChanged();
            };

            var section = Card(panel);
            section.Margin = new Thickness(0, 0, 0, 12);
            return section;
        }

        private UIElement BuildResults()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var metrics = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            for (var i = 0; i < 5; i++)
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(8) });
            AddMetric(metrics, 0, "담은 짐", count);
            AddMetric(metrics, 2, "사용한 박스", boxes);
            AddMetric(metrics, 4, "전체 공간 사용률", utilization);
            grid.Children.Add(metrics);

            var center = new Grid { Background = Paint("#111B28") };
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            center.RowDefinitions.Add(new RowDefinition());
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var viewBar = new DockPanel { Margin = new Thickness(12, 10, 12, 3), LastChildFill = true };
            var cameraBar = Horizontal();
            var top = ButtonFor("위에서");
            var reset = ButtonFor("시점 초기화");
            reset.Margin = new Thickness(5, 0, 0, 0);
            top.Click += (sender, args) => scene.TopView();
            reset.Click += (sender, args) => scene.ResetCamera();
            cameraBar.Children.Add(top);
            cameraBar.Children.Add(reset);
            DockPanel.SetDock(cameraBar, Dock.Right);
            viewBar.Children.Add(cameraBar);
            AutomationProperties.SetName(boxPicker, "표시할 박스");
            boxPicker.HorizontalAlignment = HorizontalAlignment.Left;
            viewBar.Children.Add(boxPicker);
            center.Children.Add(viewBar);
            Grid.SetRow(scene, 1);
            center.Children.Add(scene);

            var caption = new StackPanel { Margin = new Thickness(12, 1, 12, 9) };
            caption.Children.Add(dimensions);
            var cameraHint = Text("오른쪽 드래그로 회전 · 휠로 확대 · 왼쪽 클릭으로 짐 선택", 11, Paint("#9CB4CA"), false, true);
            cameraHint.Margin = new Thickness(0, 3, 0, 0);
            caption.Children.Add(cameraHint);
            Grid.SetRow(caption, 2);
            center.Children.Add(caption);
            var viewCard = new Border { Child = center, CornerRadius = new CornerRadius(7), ClipToBounds = true };
            Grid.SetRow(viewCard, 1);
            grid.Children.Add(viewCard);

            var details = new StackPanel();
            var stepBar = new DockPanel { LastChildFill = true };
            var stepTitle = Text("적재 순서", 12, Ink, true);
            stepTitle.VerticalAlignment = VerticalAlignment.Center;
            stepTitle.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(stepTitle, Dock.Left);
            stepBar.Children.Add(stepTitle);
            var paging = Horizontal();
            paging.Children.Add(backPage);
            displayRange.Margin = new Thickness(6, 0, 6, 0);
            displayRange.VerticalAlignment = VerticalAlignment.Center;
            paging.Children.Add(displayRange);
            paging.Children.Add(nextPage);
            DockPanel.SetDock(paging, Dock.Right);
            stepBar.Children.Add(paging);
            steps.VerticalAlignment = VerticalAlignment.Center;
            steps.Margin = new Thickness(0, 0, 8, 0);
            AutomationProperties.SetName(steps, "적재 순서 표시 개수");
            stepBar.Children.Add(steps);
            details.Children.Add(stepBar);

            var legendScroll = new ScrollViewer { Content = legend, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 48 };
            legend.Margin = new Thickness(0, 4, 0, 1);
            details.Children.Add(legendScroll);
            inspected.Margin = new Thickness(0, 4, 0, 0);
            details.Children.Add(inspected);
            var remainder = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            var remainderTitle = Text("남은 짐", 12, Ink, true);
            remainderTitle.Margin = new Thickness(0, 0, 8, 0);
            remainder.Children.Add(remainderTitle);
            remainder.Children.Add(new ScrollViewer { Content = leftovers, MaxHeight = 41,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            details.Children.Add(remainder);
            var detailsCard = Card(details);
            detailsCard.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(detailsCard, 2);
            grid.Children.Add(detailsCard);
            return grid;
        }

        private async Task RunSimulation()
        {
            CommitEdits();
            var containerInputs = containerRows.ToArray();
            var itemInputs = itemRows.ToArray();
            ContainerType[] containers;
            ItemType[] items;
            try
            {
                if (containerInputs.Length == 0) throw new ArgumentException("담을 박스를 한 종류 이상 추가하세요.");
                if (itemInputs.Length == 0) throw new ArgumentException("담길 짐을 한 종류 이상 추가하세요.");
                containers = containerInputs.Select((row, index) => ReadRow(() => row.AsContainer(), "담을 박스", index)).ToArray();
                items = itemInputs.Select((row, index) => ReadRow(() => row.AsItem(index), "담길 짐", index)).ToArray();
            }
            catch (ArgumentException error)
            {
                status.Text = error.Message;
                return;
            }

            var saveIssue = SaveInputs();
            var useMoreTime = thorough.IsChecked == true;
            using (var token = new CancellationTokenSource())
            {
                running = token;
                run.IsEnabled = thorough.IsEnabled = editors.IsEnabled = false;
                cancel.Visibility = Visibility.Visible;
                status.Text = "배치를 탐색하고 있습니다…";
                try
                {
                    var solution = await Task.Run(() => Packer.Solve(containers, items, useMoreTime, token.Token));
                    if (!closing)
                    {
                        resultBoxRows.Clear();
                        for (var i = 0; i < containers.Length; i++)
                            resultBoxRows.Add(containers[i], containerInputs[i]);
                        resultItemRows = itemInputs;
                        ShowSolution(solution, items);
                        if (saveIssue != null) status.Text += "  " + saveIssue;
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!closing) status.Text = "배치 탐색을 중지했습니다.";
                }
                catch (Exception error)
                {
                    if (!closing) status.Text = "배치를 계산하지 못했습니다. " + error.Message;
                }
                finally
                {
                    running = null;
                    if (!closing)
                    {
                        run.IsEnabled = thorough.IsEnabled = editors.IsEnabled = true;
                        cancel.Visibility = Visibility.Collapsed;
                    }
                }
            }
        }

        private static T ReadRow<T>(Func<T> read, string section, int index)
        {
            try { return read(); }
            catch (ArgumentException error) { throw new ArgumentException($"{section} {index + 1}행 — {error.Message}"); }
        }

        private void ShowSolution(Solution solution, ItemType[] items)
        {
            count.Text = $"{solution.Count:N0} / {solution.Total:N0}";
            boxes.Text = solution.Boxes.Count.ToString("N0");
            utilization.Text = solution.Fill.ToString("P1");
            var packed = new long[items.Length];
            foreach (var box in solution.Boxes)
            foreach (var item in box.Items)
                packed[item.Item.Index]++;
            var remainder = items.Where(item => item.Quantity > packed[item.Index])
                .Select(item => $"{item.Name} {item.Quantity - packed[item.Index]:N0}개").ToArray();
            leftovers.Text = remainder.Length == 0 ? "없음" : string.Join("  ·  ", remainder);
            boxPicker.ItemsSource = solution.Boxes.Select((box, i) => new BoxChoice(box, i)).ToArray();
            boxPicker.SelectedIndex = solution.Boxes.Count == 0 ? -1 : 0;
            if (solution.Boxes.Count == 0) SelectBox(null);

            var evidence = solution.BoxesCertified ? "최대 적재 수량과 최소 박스 수 확인" :
                solution.CountCertified ? "최대 적재 수량 확인 · 박스 수는 탐색 결과" : "탐색에서 찾은 가장 좋은 배치";
            status.Text = $"{evidence}  ·  {solution.Elapsed.TotalSeconds:0.00}초";
            if (solution.TimedOut) status.Text += "  ·  탐색 시간 한도 도달";
        }

        private void SelectBox(PackedBox box)
        {
            selected = box;
            InputRow input = null;
            if (box != null) resultBoxRows.TryGetValue(box.Type, out input);
            HighlightRow(ref highlightedBox, input, containersGrid);
            pageStart = 0;
            boxPicker.IsEnabled = boxPicker.HasItems;
            scene.SetBox(box);
            legend.Children.Clear();
            if (box == null)
                dimensions.Text = "시뮬레이션을 실행해 배치를 확인하세요.";
            else
            {
                var type = box.Type;
                dimensions.Text = $"외부 {type.Outer} mm   ·   내부 {type.Inner} mm   ·   두께 {Size3.Mm(type.Wall)} mm   ·   {box.Fill:P1}";
                foreach (var group in box.Items.GroupBy(item => item.Item))
                {
                    var row = Horizontal();
                    row.Margin = new Thickness(0, 2, 12, 0);
                    row.Children.Add(new Border { Background = new SolidColorBrush(PackingViewport.ItemColor(group.Key.Index)),
                        Width = 9, Height = 9, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 5, 0) });
                    row.Children.Add(Text($"{group.Key.Name} {group.Count():N0}", 12, Ink));
                    legend.Children.Add(row);
                }
            }

            ResetPreviewSlider();
        }

        private void ChangePage(int delta)
        {
            if (selected == null) return;
            pageStart = Math.Max(0, Math.Min((selected.Items.Count - 1) / PreviewPageSize * PreviewPageSize, pageStart + delta));
            ResetPreviewSlider();
        }

        private void ResetPreviewSlider()
        {
            var total = selected?.Items.Count ?? 0;
            updatingSteps = true;
            steps.Maximum = Math.Min(PreviewPageSize, total - pageStart);
            steps.Value = steps.Maximum;
            steps.IsEnabled = total > 0;
            updatingSteps = false;
            backPage.Visibility = nextPage.Visibility = total > PreviewPageSize ? Visibility.Visible : Visibility.Collapsed;
            backPage.IsEnabled = pageStart > 0;
            nextPage.IsEnabled = pageStart + PreviewPageSize < total;
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            var visible = (int)steps.Value;
            var total = selected?.Items.Count ?? 0;
            scene.SetVisibleRange(pageStart, visible);
            InspectPlacement(null);
            displayRange.Text = total > PreviewPageSize && visible > 0 ?
                $"{pageStart + 1:N0}–{pageStart + visible:N0} / {total:N0}" : $"{visible:N0} / {total:N0}";
        }

        private void InspectPlacement(Placement placement)
        {
            var index = placement?.Item.Index ?? -1;
            var input = index >= 0 && index < resultItemRows.Length ? resultItemRows[index] : null;
            HighlightRow(ref highlightedItem, input, itemsGrid);
            if (placement == null)
            {
                inspected.Text = InspectHint;
                return;
            }
            var bounds = placement.Bounds;
            inspected.Text = $"{placement.Item.Name}   ·   배치 치수 {bounds.Size} mm   ·   내부 기준 위치 ({Size3.Mm(bounds.X)}, {Size3.Mm(bounds.Y)}, {Size3.Mm(bounds.Z)}) mm";
        }

        private static void HighlightRow(ref InputRow current, InputRow next, DataGrid grid)
        {
            if (ReferenceEquals(current, next)) return;
            if (current != null) current.IsPreviewHighlighted = false;
            current = next;
            if (current == null) return;
            current.IsPreviewHighlighted = true;
            grid.ScrollIntoView(current);
        }

        private void OpenCatalog(bool isContainer)
        {
            CommitEdits();
            var title = isContainer ? "박스 목록" : "물건 목록";
            try
            {
                new CatalogWindow(this, isContainer, CatalogStore.Load(isContainer),
                    (items, quantity) => AddFromCatalog(isContainer, items, quantity)).ShowDialog();
            }
            catch (IOException) { status.Text = $"저장된 {title}을 열 수 없습니다."; }
            catch (UnauthorizedAccessException) { status.Text = $"저장된 {title}을 읽을 권한이 없습니다."; }
            catch (SerializationException) { status.Text = $"저장된 {title}의 형식을 읽을 수 없습니다."; }
        }

        private void AddFromCatalog(bool isContainer, CatalogItem[] selected, int quantity)
        {
            var rows = isContainer ? containerRows : itemRows;
            var newRows = new List<InputRow>();
            var updatedCounts = new Dictionary<InputRow, int>();
            foreach (var item in selected)
            {
                int? thickness = isContainer ? item.Wall : (int?)null;
                var existing = rows.FirstOrDefault(row => row.TryGetMatchingQuantity(item.Name, item.Size, thickness, out _));
                if (existing == null)
                {
                    newRows.Add(item.ToInputRow(quantity));
                    continue;
                }
                var current = updatedCounts.TryGetValue(existing, out var updated)
                    ? updated : InputRow.ParseQuantity(existing.Quantity);
                if (current > int.MaxValue - quantity)
                    throw new ArgumentException($"{item.Name}의 합계 수량이 입력 범위를 넘습니다.");
                updatedCounts[existing] = current + quantity;
            }

            foreach (var entry in updatedCounts) entry.Key.Quantity = entry.Value.ToString();
            foreach (var row in newRows) rows.Add(row);
            MarkChanged();
            var saveIssue = SaveInputs();
            if (saveIssue != null) status.Text += "  " + saveIssue;
        }

        private void ReplaceWithExample()
        {
            if (containerRows.Count + itemRows.Count > 0 && MessageBox.Show(this,
                "현재 입력을 예제 데이터로 바꿀까요?", "예제 불러오기", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var example = InputData.Example();
            containerRows.Clear();
            itemRows.Clear();
            foreach (var row in example.Containers) containerRows.Add(row);
            foreach (var row in example.Items) itemRows.Add(row);
            MarkChanged();
        }

        private void MarkChanged()
        {
            if (running == null)
            {
                resultBoxRows.Clear();
                resultItemRows = Array.Empty<InputRow>();
                HighlightRow(ref highlightedBox, null, containersGrid);
                InspectPlacement(null);
                status.Text = "입력이 변경되었습니다. 시뮬레이션을 실행하면 결과가 갱신됩니다.";
            }
        }

        private void CommitEdits()
        {
            foreach (var grid in new[] { containersGrid, itemsGrid })
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
        }

        private string SaveInputs()
        {
            try
            {
                new InputData { Containers = containerRows.ToList(), Items = itemRows.ToList() }.Save();
                return null;
            }
            catch (IOException) { return "입력 파일을 저장하지 못했습니다."; }
            catch (UnauthorizedAccessException) { return "입력 파일에 쓸 수 없습니다."; }
            catch (SerializationException) { return "입력 파일을 저장할 수 없습니다."; }
        }

        private sealed class BoxChoice
        {
            public PackedBox Box { get; }
            public string Label { get; }
            public BoxChoice(PackedBox box, int index)
            {
                Box = box;
                Label = $"{index + 1}. {box.Type.Name} · {box.Items.Count:N0}개";
            }
        }

        internal static DataGridTextColumn Column(string title, string property, DataGridLength width, double minWidth = 35, bool readOnly = false) =>
            new DataGridTextColumn
            {
                Header = title, Width = width, MinWidth = minWidth, IsReadOnly = readOnly,
                Binding = new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay }
            };

        private static Style PreviewCellStyle(Brush highlight)
        {
            var style = new Style(typeof(DataGridCell));
            var previewed = new DataTrigger { Binding = new Binding(nameof(InputRow.IsPreviewHighlighted)), Value = true };
            previewed.Setters.Add(new Setter(Control.BackgroundProperty, highlight));
            previewed.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
            style.Triggers.Add(previewed);
            return style;
        }

        private static void AddMetric(Grid grid, int column, string caption, TextBlock metric)
        {
            var stack = new StackPanel();
            stack.Children.Add(Text(caption, 12, Muted));
            metric.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(metric);
            var card = Card(stack);
            card.Padding = new Thickness(11, 7, 11, 7);
            Grid.SetColumn(card, column);
            grid.Children.Add(card);
        }

        internal static Border Card(UIElement child) => new Border
        {
            Background = Surface, BorderThickness = new Thickness(1), BorderBrush = Rule,
            Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(7), Child = child
        };

        internal static Button ButtonFor(string title, bool primary = false) => new Button
        {
            Content = title, Padding = new Thickness(primary ? 17 : 9, 3, primary ? 17 : 9, 3),
            MinHeight = primary ? 38 : 28, FontSize = primary ? 14 : 12, Foreground = primary ? Surface : Ink,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Background = primary ? Accent : AccentTint, BorderBrush = primary ? Accent : Rule,
            BorderThickness = new Thickness(1), Cursor = System.Windows.Input.Cursors.Hand
        };

        internal static StackPanel Horizontal() => new StackPanel { Orientation = Orientation.Horizontal };
        internal static TextBlock Text(string value, double size, Brush color, bool bold = false, bool wrap = false) =>
            new TextBlock { Text = value, FontSize = size, Foreground = color,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        private static Brush Paint(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
    }
}
