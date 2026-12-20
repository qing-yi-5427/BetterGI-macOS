using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;

namespace BetterGenshinImpact.Mac.Views;

/// <summary>独立任务行图标，使用矢量线条适配不同倍率。</summary>
internal static class SoloIcons
{
    /// <summary>图标均使用 24 点画布，使用统一蓝色描边。</summary>
    internal static Path Draw(string key)
    {
        var shape = key switch
        {
            "cards" => "M12 2L22 12 12 22 2 12Z M12 2V22 M2 12H22 M12 9L15 12 12 15 9 12Z",
            "tree" => "M12 2L5 10H8L3 17H21L16 10H19Z M12 17V22",
            "fight" => "M3 3L8 4 19 15 15 19 4 8Z M14 20L20 14 M17 17L22 22 M4 14L10 20 M7 17L2 22 M6 16L9 13 M15 9L20 4 21 3 20 8 17 11",
            "domain" => "M3 15V10A9 9 0 0 1 21 10V15L17 19H15V22H9V19H7Z M7 10L10 12 7 14Z M17 10L14 12 17 14Z",
            "boss" => "M4 21V3L13 5 20 3V14L13 16 4 14 M9 21H1 M13 7V13 M10 10H16",
            "stygian" => "M12 8L16 2 21 7 16 11 M16 13L22 16 19 22 13 16 M11 16L5 22 2 16 8 13 M8 11L3 7 8 2 12 8 M12 9A3 3 0 1 1 11.99 9",
            "fish" => "M2 12Q9 1 17 10L22 6V18L17 14Q9 23 2 12Z M7 11V12 M12 7Q16 12 12 17",
            "flower" => "M12 9C3 -1 21 -1 12 9 M15 12C25 3 25 21 15 12 M12 15C21 25 3 25 12 15 M9 12C-1 21 -1 3 9 12 M12 9A3 3 0 1 1 11.99 9",
            "music" => "M9 17V5L21 2V15 M9 9L21 6 M9 17A3.5 3 0 1 1 8.99 17 M21 15A3.5 3 0 1 1 20.99 15",
            "cook" => "M2 11H22Q20 20 12 20T2 11Z M7 22H17 M7 8Q10 6 7 3 M12 7Q15 5 12 2 M17 8Q20 6 17 3",
            "combo" => "M10 3H14V7H10Z M12 7V12 M4 17V12H20V17 M2 17H6V21H2Z M10 17H14V21H10Z M18 17H22V21H18Z M12 12V17",
            "artifact" => "M5 2H19L18 11Q12 19 6 11Z M12 15V22 M6 22H18 M9 6L12 9 15 6",
            "ticket" => "M2 5H22V10A2 2 0 0 0 22 14V19H2V14A2 2 0 0 0 2 10Z M9 6V8 M9 11V13 M9 16V18",
            "mail" => "M2 5H22V19H2Z M2 5L12 13 22 5",
            "book" => "M12 6L3 3V18L12 21 21 18V3L12 6V21",
            "gift" => "M2 8H22V12H2Z M4 12V21H20V12 M12 8V21 M12 8Q3 7 6 3T12 8Q21 7 18 3T12 8",
            "pot" => "M5 9H19Q24 20 12 20T5 9 M4 9Q-2 6 3 15L6 16 M19 10L23 7 20 15 M8 6H16 M12 6V3",
            _ => "M9 2H15 M10 2V10L3 19Q2 22 6 22H18Q22 22 21 19L14 10V2 M7 14H17"
        };
        return new Path { Data = Geometry.Parse(shape), Stroke = new SolidColorBrush(Color.Parse("#4085CC")),
            Width = 21, Height = 21, Stretch = Stretch.Uniform, StrokeThickness = 1.65,
            StrokeLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
}
