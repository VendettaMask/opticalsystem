using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

internal static class OperandRowContextMenu
{
    internal static void SelectRows(DataGrid grid, IEnumerable<object> items)
    {
        grid.SelectedItems.Clear();
        foreach (var item in items) grid.SelectedItems.Add(item);
    }

    // Commands use zero-based operand indices in table order, never display-only rows such as APER.
    internal static void Attach(DataGrid grid, IWorkspaceEventStream events,
        Func<object?, int?> rowNumber, Action<int> insert, Action<int[]> delete, Action<int[]> copy,
        Action<int[]> paste, Func<int[], int> pasteCount, bool pasteValues = false, Func<bool>? isEmpty = null,
        Action<int, int>? move = null, bool rowClipboardShortcuts = false)
    {
        grid.SelectionMode = DataGridSelectionMode.Extended;
        var above = UiLocalization.BindMenuItem(new MenuItem(), "上插入");
        var below = UiLocalization.BindMenuItem(new MenuItem(), "下插入");
        var copyItem = new MenuItem();
        var pasteItem = new MenuItem();
        var deleteItem = new MenuItem();
        var first = UiLocalization.BindMenuItem(new MenuItem(), "插入操作数");
        var up = UiLocalization.BindMenuItem(new MenuItem(), "上移");
        var down = UiLocalization.BindMenuItem(new MenuItem(), "下移");
        Control[] moves = move is null ? [] : [up, down];
        Control[] rowCommands = [above, below, .. moves, new Separator(), copyItem, pasteItem, new Separator(), deleteItem];
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Pointer,
            ItemsSource = rowCommands
        };
        grid.ContextMenu = menu;
        int[]? selection = null;
        int anchor = 0;
        int pasteRows = 0;
        long revision = 0;
        int[] Selected() => grid.SelectedItems.Cast<object>().Select(rowNumber).OfType<int>()
            .Select(number => number - 1).Order().ToArray();

        void UpdateLabels()
        {
            static string Counted(string label, int count) => count > 1 ? $"{label} ({count})" : label;
            var count = selection?.Length ?? 0;
            copyItem.Header = Counted(UiLocalization.Text("复制"), count);
            deleteItem.Header = Counted(UiLocalization.Text("删除"), count);
            pasteItem.Header = Counted(pasteValues ? UiLocalization.Text("粘贴各配置值") : UiLocalization.Text("粘贴"), pasteRows);
        }
        UiLocalization.BindLanguage(menu, UpdateLabels);

        void PasteIfAvailable(int[] indices)
        {
            if (pasteCount(indices) > 0) paste(indices);
        }

        if (rowClipboardShortcuts)
        {
            var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            copyItem.InputGesture = new KeyGesture(Key.C, modifier);
            pasteItem.InputGesture = new KeyGesture(Key.V, modifier);
            // Run before DataGrid's native cell copy, but leave text editing to the editor.
            grid.AddHandler(InputElement.KeyDownEvent, (_, args) =>
            {
                if (args.KeyModifiers != modifier || args.Key is not (Key.C or Key.V) || menu.IsOpen ||
                    args.Source is TextBox || (args.Source as Control)?.FindAncestorOfType<TextBox>() is not null) return;
                args.Handled = true;
                if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) ||
                    !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
                var indices = Selected();
                if (args.Key == Key.C)
                {
                    if (indices.Length > 0) copy(indices);
                }
                else if (indices.Length > 0 || isEmpty?.Invoke() == true)
                    PasteIfAvailable(indices);
            }, RoutingStrategies.Tunnel);
        }

        // Native cells may collapse a selection on right press, before ContextRequested.
        grid.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
        {
            if (grid.SelectedItems.Count < 2 || !args.GetCurrentPoint(grid).Properties.IsRightButtonPressed) return;
            var source = args.Source as Control;
            var item = (source as DataGridRow ?? source?.FindAncestorOfType<DataGridRow>())?.DataContext;
            if (item is not null && grid.SelectedItems.Contains(item)) args.Handled = true;
        }, RoutingStrategies.Tunnel);

        grid.AddHandler(InputElement.ContextRequestedEvent, (sender, args) =>
        {
            args.Handled = true;
            selection = null;
            if (isEmpty?.Invoke() == true)
            {
                selection = [];
                revision = events.Revision;
                pasteRows = pasteCount(selection);
                pasteItem.IsEnabled = pasteRows > 0;
                UpdateLabels();
                menu.ItemsSource = pasteRows > 0 ? new Control[] { first, pasteItem } : new Control[] { first };
                menu.Open(grid);
                return;
            }
            var source = args.Source as Control;
            var visualRow = source as DataGridRow ?? source?.FindAncestorOfType<DataGridRow>();
            var item = visualRow?.DataContext;
            if (item is null && !args.TryGetPosition(grid, out _)) item = grid.SelectedItem;
            if (rowNumber(item) is not { } number) return;
            if (!grid.IsReadOnly && (!grid.CommitEdit(DataGridEditingUnit.Cell, true)
                || !grid.CommitEdit(DataGridEditingUnit.Row, true))) return;

            grid.Focus();
            if (!grid.SelectedItems.Contains(item)) grid.SelectedItem = item;
            anchor = number - 1;
            selection = Selected();
            if (!selection.Contains(anchor)) return;
            if (move is not null)
            {
                up.IsEnabled = selection.Length == 1 && anchor > 0;
                down.IsEnabled = selection.Length == 1 && anchor + 1 < grid.ItemsSource!.Cast<object>().Count();
            }
            revision = events.Revision;
            pasteRows = pasteCount(selection);
            pasteItem.IsEnabled = pasteRows > 0;
            UpdateLabels();
            menu.ItemsSource = rowCommands;
            menu.Open(grid);
        }, RoutingStrategies.Tunnel);
        first.Click += (_, _) =>
        {
            menu.Close();
            if (events.Revision == revision && isEmpty?.Invoke() == true) insert(0);
        };
        above.Click += (_, _) => Run(_ => insert(anchor));
        below.Click += (_, _) => Run(_ => insert(anchor + 1));
        up.Click += (_, _) => Run(_ => move?.Invoke(anchor, -1));
        down.Click += (_, _) => Run(_ => move?.Invoke(anchor, 1));
        copyItem.Click += (_, _) => Run(copy);
        pasteItem.Click += (_, _) => Run(PasteIfAvailable);
        deleteItem.Click += (_, _) => Run(delete);
        menu.Closed += (_, _) => selection = null;

        void Run(Action<int[]> command)
        {
            var indices = selection;
            menu.Close();
            if (indices is null || events.Revision != revision || !indices.SequenceEqual(Selected())) return;
            if (indices.Length == 0 && isEmpty?.Invoke() != true) return;
            command(indices);
        }
    }
}
