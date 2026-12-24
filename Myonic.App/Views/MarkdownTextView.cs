using Microsoft.Maui.Controls.Shapes;
using Myonic.Core.Formatting;

namespace Myonic.Views;

/// <summary>
/// Нативный рендерер Markdown (на базе Label/FormattedString), корректно реагирующий
/// на смену светлой и тёмной темы без WebView и сторонних библиотек.
/// </summary>
public sealed class MarkdownTextView : ContentView
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text),
        typeof(string),
        typeof(MarkdownTextView),
        defaultValue: string.Empty,
        propertyChanged: OnTextChanged);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public static readonly BindableProperty BaseFontSizeProperty = BindableProperty.Create(
        nameof(BaseFontSize),
        typeof(double),
        typeof(MarkdownTextView),
        defaultValue: 13.0,
        propertyChanged: OnTextChanged);

    public double BaseFontSize
    {
        get => (double)GetValue(BaseFontSizeProperty);
        set => SetValue(BaseFontSizeProperty, value);
    }

    private readonly VerticalStackLayout _container;

    public MarkdownTextView()
    {
        _container = new VerticalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Fill
        };
        Content = _container;
    }

    private static void OnTextChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is MarkdownTextView view)
        {
            view.Render();
        }
    }

    private void Render()
    {
        _container.Children.Clear();
        var blocks = MarkdownParser.Parse(Text);
        if (blocks.Count == 0) return;

        var baseSize = BaseFontSize > 0 ? BaseFontSize : 13.0;

        for (int idx = 0; idx < blocks.Count; idx++)
        {
            var block = blocks[idx];
            var isFirst = idx == 0;

            switch (block.Kind)
            {
                case MarkdownBlockKind.Heading1:
                {
                    var label = BuildLabel(block.Spans, baseSize + 3.5, forceBold: true, colorKey: "KineticVolt");
                    label.Margin = new Thickness(0, isFirst ? 0 : 10, 0, 2);
                    _container.Children.Add(label);
                    break;
                }
                case MarkdownBlockKind.Heading2:
                {
                    var label = BuildLabel(block.Spans, baseSize + 2.0, forceBold: true, colorKey: "KineticVolt");
                    label.Margin = new Thickness(0, isFirst ? 0 : 8, 0, 1);
                    _container.Children.Add(label);
                    break;
                }
                case MarkdownBlockKind.Heading3:
                {
                    var label = BuildLabel(block.Spans, baseSize + 0.8, forceBold: true, colorKey: "KineticText");
                    label.Margin = new Thickness(0, isFirst ? 0 : 6, 0, 0);
                    _container.Children.Add(label);
                    break;
                }
                case MarkdownBlockKind.Paragraph:
                {
                    _container.Children.Add(BuildLabel(block.Spans, baseSize, forceBold: false, colorKey: "KineticText"));
                    break;
                }
                case MarkdownBlockKind.BulletItem:
                case MarkdownBlockKind.NumberedItem:
                {
                    var grid = new Grid
                    {
                        ColumnDefinitions =
                        [
                            new ColumnDefinition(GridLength.Auto),
                            new ColumnDefinition(GridLength.Star)
                        ],
                        ColumnSpacing = 8,
                        Margin = new Thickness(block.IndentLevel * 14, 0, 0, 0),
                        HorizontalOptions = LayoutOptions.Fill
                    };

                    var prefixLabel = new Label
                    {
                        Text = block.Prefix ?? "•",
                        FontSize = baseSize,
                        FontAttributes = block.Kind == MarkdownBlockKind.NumberedItem ? FontAttributes.Bold : FontAttributes.None,
                        VerticalOptions = LayoutOptions.Start,
                        HorizontalOptions = LayoutOptions.Start
                    };
                    prefixLabel.SetDynamicResource(Label.TextColorProperty, "KineticVolt");

                    var bodyLabel = BuildLabel(block.Spans, baseSize, forceBold: false, colorKey: "KineticText");
                    Grid.SetColumn(bodyLabel, 1);

                    grid.Children.Add(prefixLabel);
                    grid.Children.Add(bodyLabel);
                    _container.Children.Add(grid);
                    break;
                }
                case MarkdownBlockKind.Quote:
                {
                    var quoteGrid = new Grid
                    {
                        ColumnDefinitions =
                        [
                            new ColumnDefinition(new GridLength(3)),
                            new ColumnDefinition(GridLength.Star)
                        ],
                        ColumnSpacing = 10,
                        Margin = new Thickness(0, 2)
                    };

                    var bar = new BoxView
                    {
                        WidthRequest = 3,
                        VerticalOptions = LayoutOptions.Fill
                    };
                    bar.SetDynamicResource(BoxView.ColorProperty, "KineticVolt");

                    var label = BuildLabel(block.Spans, baseSize, forceBold: false, colorKey: "KineticTextSecondary", forceItalic: true);
                    Grid.SetColumn(label, 1);

                    quoteGrid.Children.Add(bar);
                    quoteGrid.Children.Add(label);
                    _container.Children.Add(quoteGrid);
                    break;
                }
                case MarkdownBlockKind.CodeBlock:
                {
                    var border = new Border
                    {
                        StrokeThickness = 1,
                        StrokeShape = new RoundRectangle { CornerRadius = 8 },
                        Padding = new Thickness(10, 8),
                        Margin = new Thickness(0, 2)
                    };
                    border.SetDynamicResource(Border.BackgroundColorProperty, "KineticCanvas");
                    border.SetDynamicResource(Border.StrokeProperty, "KineticBorderSubtleBrush");

                    var codeLabel = new Label
                    {
                        Text = block.Spans.FirstOrDefault()?.Text ?? string.Empty,
                        FontSize = Math.Max(11.0, baseSize - 1.0),
                        FontFamily = DeviceInfo.Platform == DevicePlatform.Android ? "monospace" : "Consolas",
                        LineBreakMode = LineBreakMode.WordWrap
                    };
                    codeLabel.SetDynamicResource(Label.TextColorProperty, "KineticText");

                    border.Content = codeLabel;
                    _container.Children.Add(border);
                    break;
                }
                case MarkdownBlockKind.Divider:
                {
                    var divider = new BoxView
                    {
                        HeightRequest = 1,
                        Margin = new Thickness(0, 4)
                    };
                    divider.SetDynamicResource(BoxView.ColorProperty, "KineticBorderSubtle");
                    _container.Children.Add(divider);
                    break;
                }
            }
        }
    }

    private static Label BuildLabel(
        IReadOnlyList<MarkdownSpan> spans,
        double fontSize,
        bool forceBold,
        string colorKey,
        bool forceItalic = false)
    {
        var formatted = new FormattedString();
        foreach (var part in spans)
        {
            var isBold = forceBold || part.IsBold;
            var isItalic = forceItalic || part.IsItalic;

            var attrs = FontAttributes.None;
            if (isBold) attrs |= FontAttributes.Bold;
            if (isItalic) attrs |= FontAttributes.Italic;

            var span = new Span
            {
                Text = part.Text,
                FontSize = part.IsCode ? Math.Max(11.0, fontSize - 0.5) : fontSize,
                FontAttributes = attrs
            };

            if (part.IsCode)
            {
                span.FontFamily = DeviceInfo.Platform == DevicePlatform.Android ? "monospace" : "Consolas";
                span.SetDynamicResource(Span.TextColorProperty, "KineticVolt");
            }
            else
            {
                span.SetDynamicResource(Span.TextColorProperty, colorKey);
            }

            formatted.Spans.Add(span);
        }

        return new Label
        {
            FormattedText = formatted,
            LineBreakMode = LineBreakMode.WordWrap,
            LineHeight = 1.25,
            HorizontalOptions = LayoutOptions.Fill
        };
    }
}
