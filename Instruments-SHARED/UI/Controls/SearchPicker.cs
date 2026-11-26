using System;
using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace Norsyn.Instruments.UI.Controls;

/// <summary>
/// A text field with a filtered pick list under it (spec, editor → family picker: "dynamic searchable picker", grouped by
/// category, connector count, footer "N of M family types…"). The text and the list are separate on purpose: the list
/// changing (filtering as you type, a model reload that drops a type) never changes the text, so a name that is not in
/// the model stays in the row. WPF's editable ComboBox couples the two and blanks the text when its selected item leaves
/// the list. Built from standard controls, so the central theme styles them; the popup frame is the theme's Panel.Popup.
/// </summary>
public sealed class SearchPicker : Grid
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SearchPicker),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, null, null, false,
            UpdateSourceTrigger.PropertyChanged));

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(SearchPicker), new PropertyMetadata(null, (d, _) => ((SearchPicker)d).Rebuild()));

    /// <summary>Property of an item shown and written into the text ("Name"); empty = the item itself (strings).</summary>
    public static readonly DependencyProperty DisplayPathProperty = DependencyProperty.Register(
        nameof(DisplayPath), typeof(string), typeof(SearchPicker), new PropertyMetadata("", (d, _) => ((SearchPicker)d).Rebuild()));

    /// <summary>Optional property shown dimmed on the right of each item ("ConnectorText").</summary>
    public static readonly DependencyProperty DetailPathProperty = DependencyProperty.Register(
        nameof(DetailPath), typeof(string), typeof(SearchPicker), new PropertyMetadata("", (d, _) => ((SearchPicker)d).Rebuild()));

    /// <summary>Optional property to group the list by ("Category").</summary>
    public static readonly DependencyProperty GroupPathProperty = DependencyProperty.Register(
        nameof(GroupPath), typeof(string), typeof(SearchPicker), new PropertyMetadata("", (d, _) => ((SearchPicker)d).Rebuild()));

    /// <summary>Optional line under the list.</summary>
    public static readonly DependencyProperty FooterProperty = DependencyProperty.Register(
        nameof(Footer), typeof(string), typeof(SearchPicker), new PropertyMetadata("", (d, e) => ((SearchPicker)d).OnFooterChanged()));

    private readonly TextBox field = new();
    private readonly Button opener = new() { Content = "▾", Focusable = false, ToolTip = "Show the list" };
    private readonly ListBox list = new() { MaxHeight = 320, MinWidth = 260, Focusable = false };
    private readonly TextBlock footer = new() { Margin = new Thickness(10, 5, 10, 5), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock keys = new() { Text = "↑ ↓ Enter", Margin = new Thickness(0, 5, 10, 5) };
    private readonly Popup popup = new()
    {
        Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Focusable = false,
        PopupAnimation = PopupAnimation.Fade,
    };

    private bool committing;
    private DateTime closedAt = DateTime.MinValue;

    public SearchPicker()
    {
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.SetBinding(TextBox.TextProperty, new Binding(nameof(Text))
        {
            Source = this, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        opener.SetResourceReference(StyleProperty, "Button.Icon");
        SetColumn(opener, 1);
        Children.Add(field);
        Children.Add(opener);

        footer.SetResourceReference(StyleProperty, "Text.Label");
        keys.SetResourceReference(StyleProperty, "Text.Label");
        var foot = new DockPanel();
        DockPanel.SetDock(keys, Dock.Right);
        foot.Children.Add(keys);
        foot.Children.Add(footer);
        var dock = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        dock.Children.Add(foot);
        dock.Children.Add(list);
        list.BorderThickness = new Thickness(0);
        var frame = new Border { Child = dock, Margin = new Thickness(0, 2, 0, 0) };
        frame.SetResourceReference(StyleProperty, "Panel.Popup");
        popup.Child = frame;
        popup.PlacementTarget = field;
        Children.Add(popup);

        // Every handler is an entry point WPF calls directly: each runs in Guard (UiProblem).
        field.TextChanged += (_, _) => Guard(() =>
        {
            if (field.IsKeyboardFocused && !committing) Open();
        });
        field.PreviewKeyDown += (_, e) => Guard(() => OnFieldKey(e));
        opener.Click += (_, _) => Guard(() =>
        {
            // A click on the arrow while the list is open first closes it (StaysOpen = false); don't reopen it.
            if (popup.IsOpen || DateTime.UtcNow - closedAt < TimeSpan.FromMilliseconds(250)) return;
            field.Focus();
            Open();
        });
        popup.Closed += (_, _) => closedAt = DateTime.UtcNow;
        list.PreviewMouseLeftButtonUp += (_, e) => Guard(() =>
        {
            if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem item)
                Commit(item.DataContext);
        });
        popup.Opened += (_, _) => Guard(() => popup.MinWidth = field.ActualWidth + opener.ActualWidth);
    }

    private void Guard(Action work) => UiProblem.Guard(this, work);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string DisplayPath
    {
        get => (string)GetValue(DisplayPathProperty);
        set => SetValue(DisplayPathProperty, value);
    }

    public string DetailPath
    {
        get => (string)GetValue(DetailPathProperty);
        set => SetValue(DetailPathProperty, value);
    }

    public string GroupPath
    {
        get => (string)GetValue(GroupPathProperty);
        set => SetValue(GroupPathProperty, value);
    }

    public string Footer
    {
        get => (string)GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    /// <summary>For tests and automation: the list's current items and whether it is showing.</summary>
    public ListBox List => list;

    public bool IsOpen => popup.IsOpen;

    private void Open()
    {
        if (!popup.IsOpen && list.Items.Count > 0) popup.IsOpen = true;
    }

    private void OnFieldKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                Open();
                int count = list.Items.Count;
                if (count == 0) break;
                int next = list.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                list.SelectedIndex = Math.Clamp(next, 0, count - 1);
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter when popup.IsOpen && list.SelectedItem is { } picked:
                Commit(picked);
                e.Handled = true;
                break;
            case Key.Escape when popup.IsOpen:
                popup.IsOpen = false;
                e.Handled = true; // only when open, so Esc still reaches the window otherwise
                break;
        }
    }

    private void Commit(object item)
    {
        committing = true;
        try
        {
            Text = DisplayOf(item);
            popup.IsOpen = false;
            field.Focus();
            field.CaretIndex = field.Text.Length;
        }
        finally
        {
            committing = false;
        }
    }

    private string DisplayOf(object item)
    {
        if (DisplayPath.Length == 0) return item.ToString() ?? "";
        return TypeDescriptor.GetProperties(item)[DisplayPath]?.GetValue(item)?.ToString() ?? ""; // reflection edge
    }

    /// <summary>A property callback (WPF calls it while it sets a binding), so guarded too.</summary>
    private void Rebuild() => Guard(RebuildList);

    private void RebuildList()
    {
        list.SelectedIndex = -1;
        if (ItemsSource is not { } source)
        {
            list.ItemsSource = null; // WPF edge: no list yet
            return;
        }
        var view = new ListCollectionView(source as IList ?? Copy(source));
        if (GroupPath.Length > 0) view.GroupDescriptions.Add(new PropertyGroupDescription(GroupPath));
        list.ItemsSource = view;
        list.ItemTemplate = ItemTemplate();
        list.GroupStyle.Clear();
        if (GroupPath.Length > 0) list.GroupStyle.Add(GroupHeader());
        if (popup.IsOpen && list.Items.Count == 0) popup.IsOpen = false;
    }

    private static IList Copy(IEnumerable source)
    {
        var items = new ArrayList();
        foreach (object item in source) items.Add(item);
        return items;
    }

    private void OnFooterChanged() => Guard(() =>
    {
        footer.Text = Footer;
        footer.Visibility = Footer.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    });

    private DataTemplate ItemTemplate()
    {
        var dock = new FrameworkElementFactory(typeof(DockPanel));
        if (DetailPath.Length > 0)
        {
            var detail = new FrameworkElementFactory(typeof(TextBlock));
            detail.SetValue(DockPanel.DockProperty, Dock.Right);
            detail.SetValue(MarginProperty, new Thickness(12, 0, 0, 0));
            detail.SetResourceReference(StyleProperty, "Text.Label");
            detail.SetBinding(TextBlock.TextProperty, new Binding(DetailPath));
            dock.AppendChild(detail);
        }
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, DisplayPath.Length > 0 ? new Binding(DisplayPath) : new Binding());
        dock.AppendChild(name);
        return new DataTemplate { VisualTree = dock };
    }

    private static GroupStyle GroupHeader()
    {
        var header = new FrameworkElementFactory(typeof(TextBlock));
        header.SetResourceReference(StyleProperty, "Text.GroupHeader");
        header.SetBinding(TextBlock.TextProperty, new Binding("Name"));
        return new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = header } };
    }
}
