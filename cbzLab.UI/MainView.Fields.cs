using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using cbzLab.Converters;
using cbzLab.ViewModels;

namespace cbzLab;

//the editor's field rows, one builder per kind of field
public partial class MainView
{
    //---------------------------------------------------------------- field templates
    //built in code rather than as xaml DataTemplate resources - see FieldTemplateSelector for the widget-type dispatch

    private IDataTemplate BuildFieldTemplateSelector() => new FieldTemplateSelector
    {
        EntryTemplate = new FuncDataTemplate<FieldViewModel>((f, _) => BuildEntryRow(f), true),
        TextTemplate = new FuncDataTemplate<FieldViewModel>((f, _) => BuildTextRow(f), true),
        ComboTemplate = new FuncDataTemplate<FieldViewModel>((f, _) => BuildComboRow(f), true),
        DateTemplate = new FuncDataTemplate<FieldViewModel>((f, _) => BuildDateRow(f), true),
        NumericGroupTemplate = new FuncDataTemplate<FieldViewModel>((f, _) => BuildNumericGroupRow(f), true),
    };

    //a box editing the field's own value: number keypad hints, and on losing focus the value is
    //remembered for the picker and (in that validation mode) checked
    private TextBox BuildValueBox(FieldViewModel field)
    {
        var box = new TextBox();
        box.Bind(TextBox.TextProperty, new Binding(nameof(FieldViewModel.Value)) { Mode = BindingMode.TwoWay });
        box.Bind(TextBox.PlaceholderTextProperty, new Binding(nameof(FieldViewModel.PlaceholderText)));
        FieldUi.ApplyInputHints(box, field, _schema.Constraints);
        box.LostFocus += (_, _) => _actions.FieldLeft(field);
        return box;
    }

    //typed like any date (DateFieldHelper reads full dates, year-only and "MM/yyyy"), or picked from a calendar
    private Control BuildDateRow(FieldViewModel field)
    {
        var box = new TextBox();
        box.Bind(TextBox.TextProperty, new Binding(nameof(FieldViewModel.DateDisplayValue)) { Mode = BindingMode.TwoWay });
        box.LostFocus += (_, _) => _actions.FieldLeft(field, remember: false);

        var calendar = new Button { Content = cbzLab.Mobile.Icons.Make(cbzLab.Mobile.Icons.CalendarMonth), Padding = new Thickness(6, 2) };
        ToolTip.SetTip(calendar, "Pick a date from a calendar");
        Avalonia.Automation.AutomationProperties.SetName(calendar, "Pick a date");
        calendar.Click += async (_, _) => await FieldUi.PickDateAsync(Owner, field);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var bordered = WrapWithErrorBorder(box, field);
        grid.Children.Add(bordered);
        Grid.SetColumn(calendar, 1);
        grid.Children.Add(calendar);
        return BuildRow(field, box, grid);
    }

    //Number/Count/Volume or AlternateNumber/AlternateCount side by side; each companion has its own FieldViewModel/DataContext
    private Control BuildNumericGroupRow(FieldViewModel field)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
        };
        row.Bind(StackPanel.MarginProperty, new Binding(nameof(MainViewModel.FieldMargin)) { Source = _viewModel });
        row.Children.Add(BuildNumericGroupItem(field));
        foreach (var companion in field.RowCompanions)
            row.Children.Add(BuildNumericGroupItem(companion));
        return row;
    }

    private Control BuildNumericGroupItem(FieldViewModel field)
    {
        var label = new TextBlock { FontSize = 12, Opacity = 0.7 };
        label.Bind(TextBlock.TextProperty, new Binding(nameof(FieldViewModel.Label)));

        var box = BuildValueBox(field);
        box.Width = 90;
        AttachRevertContextMenu(box, field);

        var item = new StackPanel { Spacing = 2, DataContext = field };
        item.Bind(ToolTip.TipProperty, new Binding(nameof(FieldViewModel.Tooltip)) { Source = field });
        item.Children.Add(label);
        item.Children.Add(WrapWithErrorBorder(box, field));
        item.Children.Add(BuildErrorText(field, 200));
        return item;
    }

    //Grid, not StackPanel, so the textbox column stretches when the fields-fill-width setting is on
    private Control BuildEntryRow(FieldViewModel field)
    {
        var box = BuildValueBox(field);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var bordered = WrapWithErrorBorder(box, field);
        Grid.SetColumn(bordered, 0);
        grid.Children.Add(bordered);
        var picker = BuildValuePickerButton(field, nameof(FieldViewModel.ShowPicker));
        Grid.SetColumn(picker, 1);
        grid.Children.Add(picker);

        return BuildRow(field, box, grid);
    }

    private Control BuildTextRow(FieldViewModel field)
    {
        var box = new TextBox { AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap };
        box.Bind(TextBox.TextProperty, new Binding(nameof(FieldViewModel.Value)) { Mode = BindingMode.TwoWay });
        box.Bind(TextBox.PlaceholderTextProperty, new Binding(nameof(FieldViewModel.PlaceholderText)));

        var label = new TextBlock { FontSize = 12, Opacity = 0.7 };
        label.Bind(TextBlock.TextProperty, new Binding(nameof(FieldViewModel.Label)));
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        header.Children.Add(label);
        header.Children.Add(BuildValuePickerButton(field, nameof(FieldViewModel.IsBatch)));

        AttachRevertContextMenu(box, field);
        var panel = new StackPanel { Spacing = 4, DataContext = field };
        panel.Bind(StackPanel.MarginProperty, new Binding(nameof(MainViewModel.FieldMargin)) { Source = _viewModel });
        panel.Bind(ToolTip.TipProperty, new Binding(nameof(FieldViewModel.Tooltip)) { Source = field });
        panel.Children.Add(header);
        panel.Children.Add(box);
        return panel;
    }

    //batch mode swaps the combo for a button+picker, since a plain combo can't show "N distinct values"
    private Control BuildComboRow(FieldViewModel field)
    {
        var combo = new ComboBox { ItemsSource = field.Options, MinWidth = 280 };
        combo.Bind(ComboBox.SelectedItemProperty, new Binding(nameof(FieldViewModel.Value)) { Mode = BindingMode.TwoWay });
        combo.Bind(ComboBox.PlaceholderTextProperty, new Binding(nameof(FieldViewModel.PlaceholderText)));
        combo.Bind(Visual.IsVisibleProperty, new Binding(nameof(FieldViewModel.IsBatch)) { Converter = BoolConverters.Not });

        var batchButton = new Button { MinWidth = 280, HorizontalContentAlignment = HorizontalAlignment.Left };
        batchButton.Bind(ContentControl.ContentProperty, new Binding(nameof(FieldViewModel.BatchButtonText)));
        batchButton.Bind(Visual.IsVisibleProperty, new Binding(nameof(FieldViewModel.IsBatch)));
        batchButton.Flyout = BuildValuePickerFlyout(field);

        var stack = new StackPanel { Spacing = 2, DataContext = field };
        stack.Children.Add(combo);
        stack.Children.Add(batchButton);
        return BuildRow(field, combo, stack, showErrorFeedback: false);
    }

    //shared flyout+listbox for detected/recent values, reused by every field widget type
    private FlyoutBase BuildValuePickerFlyout(FieldViewModel field)
    {
        var listBox = new ListBox { MinWidth = 300, MaxHeight = 260 };
        listBox.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(FieldViewModel.DistinctValues)) { Source = field });
        listBox.ItemTemplate = new FuncDataTemplate<DistinctValue>((dv, _) => new TextBlock { Text = dv?.Display ?? "" }, true);
        var flyout = new Flyout { Content = listBox, Placement = PlacementMode.Bottom };
        listBox.SelectionChanged += (_, _) =>
        {
            if (listBox.SelectedItem is DistinctValue dv)
                field.Value = dv.Value;
            listBox.SelectedItem = null;
            flyout.Hide();
        };
        return flyout;
    }

    private Button BuildValuePickerButton(FieldViewModel field, string visibilityProperty)
    {
        var button = new Button { Content = "▾", Padding = new Thickness(8, 2) };
        ToolTip.SetTip(button, "Choose a value");
        button.Bind(Visual.IsVisibleProperty, new Binding(visibilityProperty) { Source = field });
        button.Flyout = BuildValuePickerFlyout(field);
        return button;
    }

    //display defaults to input, but entry/combo rows pass a separate wrapper that also holds the batch picker; the context
    //menu still attaches to the actual editable control. showErrorFeedback is false for combo rows (no free-text format issues)
    private Control BuildRow(FieldViewModel field, Control input, Control? display = null, bool showErrorFeedback = true)
    {
        var label = new TextBlock { FontSize = 12, Opacity = 0.7 };
        label.Bind(TextBlock.TextProperty, new Binding(nameof(FieldViewModel.Label)));
        AttachRevertContextMenu(input, field);

        var panel = new StackPanel { Spacing = 2, DataContext = field };
        panel.Bind(StackPanel.MarginProperty, new Binding(nameof(MainViewModel.FieldMargin)) { Source = _viewModel });
        panel.Bind(ToolTip.TipProperty, new Binding(nameof(FieldViewModel.Tooltip)) { Source = field });
        panel.Children.Add(label);
        panel.Children.Add(display ?? input);
        if (showErrorFeedback)
            panel.Children.Add(BuildErrorText(field, 360));
        return panel;
    }

    private Border WrapWithErrorBorder(Control input, FieldViewModel field)
    {
        var errorBrush = GetErrorBrush();
        var border = new Border { BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(4), Child = input };
        border.Bind(Border.BorderBrushProperty, new Binding(nameof(FieldViewModel.HasError))
        {
            Source = field,
            Converter = new FuncValueConverter<bool, IBrush>(has => has ? errorBrush : Brushes.Transparent),
        });
        return border;
    }

    private TextBlock BuildErrorText(FieldViewModel field, double maxWidth)
    {
        var text = new TextBlock
        {
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = maxWidth,
            Margin = new Thickness(0, 3, 0, 0),
            Foreground = GetErrorBrush(),
        };
        text.Bind(TextBlock.TextProperty, new Binding(nameof(FieldViewModel.ErrorMessage)) { Source = field });
        text.Bind(Visual.IsVisibleProperty, new Binding(nameof(FieldViewModel.HasError)) { Source = field });
        return text;
    }

    private IBrush GetErrorBrush()
    {
        this.TryFindResource("ThErrorLbl", out var res);
        return res as IBrush ?? Brushes.OrangeRed;
    }

    //assigning TextBox.ContextMenu replaces its built-in cut/copy/paste menu entirely, so
    //this rebuilds those items by hand - without them, right-clicking selected text in a
    //field only ever offered "Revert to Saved" with no way to copy or paste
    private void AttachRevertContextMenu(Control input, FieldViewModel field)
    {
        var menu = new ContextMenu();

        if (input is TextBox textBox)
            FieldUi.AddClipboardItems(menu, textBox);

        var revert = new MenuItem { Header = "Revert to Saved" };
        revert.Click += (_, _) => _viewModel.RevertFieldToSaved(field);
        menu.Items.Add(revert);

        input.ContextMenu = menu;
    }
}
