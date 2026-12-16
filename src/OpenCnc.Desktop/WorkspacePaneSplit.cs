using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace OpenCnc.Desktop;

internal sealed class WorkspacePaneSplit
{
    private const int Divider = 10;
    private readonly GridSplitter splitter;
    private readonly FrameworkElement second;
    private readonly ColumnDefinition firstColumn = new(), dividerColumn = new(), secondColumn = new();
    private readonly RowDefinition firstRow = new(), dividerRow = new(), secondRow = new();
    private readonly Action<bool, double> save;
    private readonly double firstMinWidth, secondMinWidth, firstMinHeight, secondMinHeight;
    private readonly double defaultWide, defaultStacked;
    private double wide, tall;
    private bool? showingFirst;
    public bool Stacked { get; private set; }

    public WorkspacePaneSplit(Grid grid, GridSplitter splitter, FrameworkElement second, Action<bool, double> save,
        double wide, double tall, double defaultWide, double defaultStacked,
        double firstMinWidth, double secondMinWidth, double firstMinHeight, double secondMinHeight)
    {
        this.splitter = splitter;
        this.second = second;
        this.save = save;
        this.wide = wide;
        this.tall = tall;
        this.defaultWide = defaultWide;
        this.defaultStacked = defaultStacked;
        this.firstMinWidth = firstMinWidth;
        this.secondMinWidth = secondMinWidth;
        this.firstMinHeight = firstMinHeight;
        this.secondMinHeight = secondMinHeight;
        foreach (var column in new[] { firstColumn, dividerColumn, secondColumn }) grid.ColumnDefinitions.Add(column);
        foreach (var row in new[] { firstRow, dividerRow, secondRow }) grid.RowDefinitions.Add(row);
        splitter.DragCompleted += (_, e) => { if (!e.Canceled) StoreSize(); };
        splitter.AddHandler(Keyboard.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                splitter.Dispatcher.BeginInvoke(StoreSize, DispatcherPriority.Loaded);
        }), handledEventsToo: true);
        splitter.MouseDoubleClick += (_, e) =>
        {
            if (Stacked) tall = defaultStacked;
            else wide = defaultWide;
            Arrange(showingFirst == true, Stacked, reset: true);
            save(Stacked, Stacked ? tall : wide);
            e.Handled = true;
        };
    }

    public void Restore(double columns, double rows)
    {
        wide = columns;
        tall = rows;
        Arrange(showingFirst == true, Stacked, reset: true);
    }

    public void Arrange(bool showFirst, bool stacked, bool reset = false)
    {
        if (!reset && showingFirst == showFirst && Stacked == stacked) return;
        showingFirst = showFirst;
        Stacked = stacked;
        splitter.Visibility = showFirst ? Visibility.Visible : Visibility.Collapsed;
        splitter.ResizeDirection = stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        splitter.Cursor = stacked ? Cursors.SizeNS : Cursors.SizeWE;
        Grid.SetRow(splitter, stacked ? 1 : 0);
        Grid.SetColumn(splitter, stacked ? 0 : 1);
        Grid.SetRow(second, stacked ? 2 : 0);
        Grid.SetColumn(second, stacked ? 0 : 2);

        bool columns = showFirst && !stacked;
        bool rows = showFirst && stacked;
        firstColumn.MinWidth = columns ? firstMinWidth : 0;
        secondColumn.MinWidth = columns ? secondMinWidth : 0;
        firstRow.MinHeight = rows ? firstMinHeight : 0;
        secondRow.MinHeight = rows ? secondMinHeight : 0;
        firstColumn.Width = columns ? Star(wide) : (stacked ? Star(1) : new(0));
        dividerColumn.Width = new(columns ? Divider : 0);
        secondColumn.Width = stacked ? new(0) : Star(columns ? 1 - wide : 1);
        firstRow.Height = rows ? Star(tall) : (stacked ? new(0) : Star(1));
        dividerRow.Height = new(rows ? Divider : 0);
        secondRow.Height = stacked ? Star(rows ? 1 - tall : 1) : new(0);
    }

    private void StoreSize()
    {
        if (showingFirst != true) return;
        double first = Stacked ? firstRow.ActualHeight : firstColumn.ActualWidth;
        double secondSize = Stacked ? secondRow.ActualHeight : secondColumn.ActualWidth;
        if (first <= 0 || secondSize <= 0) return;
        double share = Math.Clamp(first / (first + secondSize), 0.10, 0.85);
        if (Stacked) tall = share;
        else wide = share;
        save(Stacked, share);
    }

    private static GridLength Star(double weight) => new(weight, GridUnitType.Star);
}
