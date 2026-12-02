using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

internal sealed partial class FirmwareMapperWindow
{
    private const double MappingCardWidth = 176;
    private const double MappingCardHeight = 48;

    private void CreateControllerMap()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Zero2Controller.png"))
        {
            var illustration = new BitmapImage();
            illustration.BeginInit();
            illustration.CacheOption = BitmapCacheOption.OnLoad;
            illustration.StreamSource = stream;
            illustration.EndInit();
            Find<Image>("ControllerImage").Source = illustration;
        }

        // Each marker uses the coordinates of its button on the scaled front view.
        // Indices refer to KeyboardLayout.Buttons and the firmware's report order.
        const bool left = false, right = true;
        AddMapping(10, left, 0, 308, new Point(363, 63), new Point(386, 63));  // L
        AddMapping(0, left, 1, 288, new Point(361, 132), new Point(383, 132));  // Up
        AddMapping(2, left, 2, 274, new Point(316, 176), new Point(340, 176));  // Left
        AddMapping(3, left, 3, 310, new Point(400, 200), new Point(422, 176));  // Right
        AddMapping(1, left, 4, 327, new Point(366, 218), new Point(383, 218));  // Down
        AddMapping(4, left, 5, 396, new Point(454, 235), new Point(475, 227));  // Select
        AddMapping(11, right, 0, 692, new Point(641, 63), new Point(620, 63));  // R
        AddMapping(8, right, 1, 708, new Point(642, 129), new Point(617, 129)); // X
        AddMapping(9, right, 2, 700, new Point(595, 151), new Point(570, 176)); // Y
        AddMapping(6, right, 3, 733, new Point(681, 176), new Point(663, 176)); // A
        AddMapping(7, right, 4, 707, new Point(642, 223), new Point(617, 223)); // B
        AddMapping(5, right, 5, 604, new Point(548, 228), new Point(525, 227)); // Start
    }

    private void AddMapping(int index, bool right, int row, double elbowX, Point approach, Point target)
    {
        string name = KeyboardLayout.Buttons[index];
        double top = 6 + row * 56;
        double cardCenter = top + MappingCardHeight / 2;
        double left = right ? rows.Width - MappingCardWidth : 0;
        double innerEdge = right ? left : MappingCardWidth;
        var normal = (Brush)window.FindResource("Leader");
        var accent = (Brush)window.FindResource("Accent");
        var border = (Brush)window.FindResource("Line");
        var line = new Polyline
        {
            Points = new PointCollection { new Point(innerEdge, cardCenter), new Point(elbowX, cardCenter), approach, target },
            Stroke = normal,
            StrokeThickness = 1.15,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };

        var output = new ComboBox
        {
            Style = (Style)window.FindResource("KeyPicker"),
            Height = 25,
            FontSize = 12,
            ItemsSource = KeyboardLayout.Choices,
            SelectedValuePath = "Usage"
        };
        AutomationProperties.SetName(output, name + " output key");
        output.SelectionChanged += (sender, args) =>
        {
            output.ToolTip = output.SelectedItem;
            if (!populating)
                UpdateControls();
        };
        outputKeys[index] = output;
        var modifiers = CreateModifierButton(index);
        modifierButtons[index] = modifiers;

        var assignment = new Grid();
        assignment.ColumnDefinitions.Add(new ColumnDefinition());
        assignment.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(71) });
        Grid.SetColumn(modifiers, 1);
        assignment.Children.Add(output);
        assignment.Children.Add(modifiers);

        string factoryKey = KeyboardLayout.Choices.First(key => key.Usage == KeyboardLayout.Factory[index]).Name;
        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            ToolTip = "Stock output key " + factoryKey,
            Margin = new Thickness(1, 0, 0, 2)
        });
        content.Children.Add(assignment);
        var card = new Border
        {
            Background = (Brush)window.FindResource("PanelFill"),
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(7, 2, 7, 2),
            Width = MappingCardWidth,
            Height = MappingCardHeight,
            Child = content
        };
        var marker = new Button
        {
            Style = (Style)window.FindResource("MapHotspot"),
            IsTabStop = false,
            ToolTip = "Edit " + name
        };
        AutomationProperties.SetName(marker, "Edit " + name);
        marker.Click += (sender, args) =>
        {
            output.Focus();
            output.IsDropDownOpen = true;
        };

        Action updateHighlight = () =>
        {
            bool highlighted = card.IsMouseOver || card.IsKeyboardFocusWithin || marker.IsMouseOver;
            line.Stroke = highlighted ? accent : normal;
            line.StrokeThickness = highlighted ? 1.65 : 1.15;
            card.BorderBrush = highlighted ? accent : border;
            marker.Tag = highlighted ? "Active" : null;
        };
        card.MouseEnter += (sender, args) => updateHighlight();
        card.MouseLeave += (sender, args) => updateHighlight();
        card.IsKeyboardFocusWithinChanged += (sender, args) => updateHighlight();
        marker.MouseEnter += (sender, args) => updateHighlight();
        marker.MouseLeave += (sender, args) => updateHighlight();

        Canvas.SetLeft(card, left);
        Canvas.SetTop(card, top);
        Canvas.SetLeft(marker, target.X - marker.Width / 2);
        Canvas.SetTop(marker, target.Y - marker.Height / 2);
        Panel.SetZIndex(line, 1);
        Panel.SetZIndex(card, 2);
        Panel.SetZIndex(marker, 3);
        rows.Children.Add(line);
        rows.Children.Add(card);
        rows.Children.Add(marker);
    }
}
