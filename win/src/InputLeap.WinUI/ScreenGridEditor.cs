using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace InputLeap.WinUI;

public sealed class ScreenGridEditor : Canvas
{
    private const double ToolbarHeight = 64;
    private const double GridTop = 72;
    private const double GridHeight = 273;
    private const double Gap = 4;
    private string?[][] _screens = [new string?[5], new string?[5], new string?[5]];
    private string? _draggedScreen;
    private Border? _dragPreview;

    public event Action<int, int>? NewScreenRequested;
    public event Action<string, int, int>? ScreenMoved;
    public event Action<string>? ScreenRemoved;
    public event Action<int, int>? ScreenEditRequested;

    public ScreenGridEditor()
    {
        Height = 425;
        MinHeight = 425;
        Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
        SizeChanged += (_, _) => Rebuild();
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        DoubleTapped += OnDoubleTapped;
    }

    public void SetScreens(string?[][] screens)
    {
        _screens = screens.Select(row => row.ToArray()).ToArray();
        Rebuild();
    }

    private Brush Stroke => (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
    private Brush Accent => Application.Current.Resources.TryGetValue("SystemControlHighlightAccentBrush", out var value) && value is Brush brush ? brush : Stroke;
    private double GridWidth => Math.Max(200, ActualWidth);
    private double CellWidth => (GridWidth - Gap * 4) / 5;
    private double CellHeight => (GridHeight - Gap * 2) / 3;

    private void Rebuild()
    {
        Children.Clear();
        AddToolbarCard(0, Symbol.Delete, "Trash");
        var description = new TextBlock { Text = "Configure the layout of your InputLeap server configuration.", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        SetLeft(description, 84); SetTop(description, 10); description.Width = Math.Max(1, GridWidth - 168); description.Height = ToolbarHeight - 10; Children.Add(description);
        AddToolbarCard(Math.Max(0, GridWidth - 76), Symbol.Remote, "New Screen");
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) AddCell(row, column);
        var instructions = new TextBlock { Text = "Drag new screens to the grid or move existing ones around.\nDrag a screen to the trashcan to delete it.\nDouble click on a screen to edit its settings.", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false, Width = GridWidth, Height = 66 };
        SetTop(instructions, GridTop + GridHeight + 8); Children.Add(instructions);
    }

    private void AddToolbarCard(double left, Symbol symbol, string text)
    {
        var card = new Border { Width = 76, Height = ToolbarHeight, BorderBrush = Stroke, BorderThickness = new Thickness(1), IsHitTestVisible = false };
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new SymbolIcon { Symbol = symbol, Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = text, TextAlignment = TextAlignment.Center });
        card.Child = stack; SetLeft(card, left); Children.Add(card);
    }

    private void AddCell(int row, int column)
    {
        var cell = new Border { Width = CellWidth, Height = CellHeight, BorderBrush = Accent, BorderThickness = new Thickness(1.5), IsHitTestVisible = false };
        var name = _screens[row][column];
        if (name is not null)
        {
            var card = new Border { Margin = new Thickness(3), BorderBrush = Accent, BorderThickness = new Thickness(1.5), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new SymbolIcon { Symbol = Symbol.Remote, HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(48, CellWidth - 12) });
            card.Child = stack; cell.Child = card;
        }
        SetLeft(cell, column * (CellWidth + Gap)); SetTop(cell, GridTop + row * (CellHeight + Gap)); Children.Add(cell);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(this).Position;
        if (IsNewScreen(point)) _draggedScreen = string.Empty;
        else if (CellAt(point) is { } cell) _draggedScreen = _screens[cell.Row][cell.Column];
        if (_draggedScreen is null) return;
        CapturePointer(args.Pointer); ShowDragPreview(point); args.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs args)
    {
        if (_draggedScreen is null) return;
        MoveDragPreview(args.GetCurrentPoint(this).Position); args.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs args)
    {
        if (_draggedScreen is null) return;
        var dragged = _draggedScreen; _draggedScreen = null; ReleasePointerCapture(args.Pointer); RemoveDragPreview();
        var point = args.GetCurrentPoint(this).Position;
        if (dragged.Length > 0 && IsTrash(point)) ScreenRemoved?.Invoke(dragged);
        else if (CellAt(point) is { } cell)
        {
            if (dragged.Length == 0) NewScreenRequested?.Invoke(cell.Row, cell.Column);
            else ScreenMoved?.Invoke(dragged, cell.Row, cell.Column);
        }
        args.Handled = true;
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (CellAt(args.GetPosition(this)) is not { } cell || _screens[cell.Row][cell.Column] is null) return;
        ScreenEditRequested?.Invoke(cell.Row, cell.Column); args.Handled = true;
    }

    private (int Row, int Column)? CellAt(Point point)
    {
        if (point.Y < GridTop || point.Y >= GridTop + GridHeight) return null;
        var column = (int)(point.X / (CellWidth + Gap));
        var row = (int)((point.Y - GridTop) / (CellHeight + Gap));
        if (row is < 0 or > 2 || column is < 0 or > 4 || point.X - column * (CellWidth + Gap) > CellWidth || point.Y - GridTop - row * (CellHeight + Gap) > CellHeight) return null;
        return (row, column);
    }

    private bool IsTrash(Point point) => point.X <= 76 && point.Y <= ToolbarHeight;
    private bool IsNewScreen(Point point) => point.X >= GridWidth - 76 && point.Y <= ToolbarHeight;
    private void ShowDragPreview(Point point)
    {
        _dragPreview = new Border { Width = Math.Min(160, CellWidth), Height = 36, BorderBrush = Stroke, BorderThickness = new Thickness(1), IsHitTestVisible = false, Opacity = 0.65, Child = new TextBlock { Text = string.IsNullOrEmpty(_draggedScreen) ? "New Screen" : _draggedScreen, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } };
        Children.Add(_dragPreview); MoveDragPreview(point);
    }

    private void MoveDragPreview(Point point) { if (_dragPreview is not null) { SetLeft(_dragPreview, Math.Max(0, point.X - _dragPreview.Width / 2)); SetTop(_dragPreview, Math.Max(0, point.Y - _dragPreview.Height / 2)); } }
    private void RemoveDragPreview() { if (_dragPreview is not null) Children.Remove(_dragPreview); _dragPreview = null; }
}
