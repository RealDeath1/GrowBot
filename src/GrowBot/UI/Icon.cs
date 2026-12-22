using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace GrowBot.UI;

/// <summary>GrowBot's line icons, drawn on a 24 x 24 grid so they look the same on every PC. They take the text colour around them.</summary>
internal sealed class Icon : Control
{
    static readonly Dictionary<string, Geometry> Shapes = new()
    {
        ["grid"] = P("M4.5,3.4h5a1.4,1.4 0 0 1 1.4,1.4v5a1.4,1.4 0 0 1 -1.4,1.4h-5a1.4,1.4 0 0 1 -1.4,-1.4v-5a1.4,1.4 0 0 1 1.4,-1.4zM14.5,3.4h5a1.4,1.4 0 0 1 1.4,1.4v5a1.4,1.4 0 0 1 -1.4,1.4h-5a1.4,1.4 0 0 1 -1.4,-1.4v-5a1.4,1.4 0 0 1 1.4,-1.4zM4.5,13h5a1.4,1.4 0 0 1 1.4,1.4v5a1.4,1.4 0 0 1 -1.4,1.4h-5a1.4,1.4 0 0 1 -1.4,-1.4v-5a1.4,1.4 0 0 1 1.4,-1.4zM14.5,13h5a1.4,1.4 0 0 1 1.4,1.4v5a1.4,1.4 0 0 1 -1.4,1.4h-5a1.4,1.4 0 0 1 -1.4,-1.4v-5a1.4,1.4 0 0 1 1.4,-1.4z"),
        ["user"] = P("M12,4.4a3.8,3.8 0 1 1 0,7.6a3.8,3.8 0 1 1 0,-7.6zM4.6,20.5a7.4,6.2 0 0 1 14.8,0"),
        ["route"] = P("M5.5,3.8a1.9,1.9 0 1 1 0,3.8a1.9,1.9 0 1 1 0,-3.8zM18.5,16.4a1.9,1.9 0 1 1 0,3.8a1.9,1.9 0 1 1 0,-3.8zM7.4,5.7H15.5a3.1,3.1 0 0 1 0,6.3H8.5a3.1,3.1 0 0 0 0,6.3H16.6"),
        ["clock"] = P("M12,3.4a8.6,8.6 0 1 1 0,17.2a8.6,8.6 0 1 1 0,-17.2zM12,7V12L15.6,14"),
        ["stopwatch"] = P("M12,6a7.4,7.4 0 1 1 0,14.8a7.4,7.4 0 1 1 0,-14.8zM12,9.2V13.4L14.6,15M9.6,2.8H14.4M12,2.8V6"),
        ["gear"] = P("M12,9.2a2.8,2.8 0 1 1 0,5.6a2.8,2.8 0 1 1 0,-5.6zM10.3,3h3.4l0.5,2.5l1.7,0.7l2.1,-1.4l2.4,2.4l-1.4,2.1l0.7,1.7l2.5,0.5v3.4l-2.5,0.5l-0.7,1.7l1.4,2.1l-2.4,2.4l-2.1,-1.4l-1.7,0.7l-0.5,2.5h-3.4l-0.5,-2.5l-1.7,-0.7l-2.1,1.4l-2.4,-2.4l1.4,-2.1l-0.7,-1.7l-2.5,-0.5v-3.4l2.5,-0.5l0.7,-1.7l-1.4,-2.1l2.4,-2.4l2.1,1.4l1.7,-0.7z"),
        ["terminal"] = P("M4.8,4.8H19.2a1.8,1.8 0 0 1 1.8,1.8V17.4a1.8,1.8 0 0 1 -1.8,1.8H4.8a1.8,1.8 0 0 1 -1.8,-1.8V6.6a1.8,1.8 0 0 1 1.8,-1.8zM7.4,9.2L10.2,12L7.4,14.8M12.2,14.8H16.4"),
        ["layers"] = P("M4.6,7.8H13.4a1.5,1.5 0 0 1 1.5,1.5V18.2a1.5,1.5 0 0 1 -1.5,1.5H4.6a1.5,1.5 0 0 1 -1.5,-1.5V9.3a1.5,1.5 0 0 1 1.5,-1.5zM9.4,7.6V5.4a1.5,1.5 0 0 1 1.5,-1.5H19.5a1.5,1.5 0 0 1 1.5,1.5V13.4a1.5,1.5 0 0 1 -1.5,1.5H15.1"),
        ["bell"] = P("M5.8,10.2a6.2,6.2 0 0 1 12.4,0V14.6L20.4,17.2H3.6L5.8,14.6zM9.8,17.4a2.2,2.4 0 0 0 4.4,0"),
        ["dollar"] = P("M12,3.2a8.8,8.8 0 1 1 0,17.6a8.8,8.8 0 1 1 0,-17.6zM14.8,9.2C14.2,8 13.1,7.8 12,7.8C10.4,7.8 9.2,8.6 9.2,9.9C9.2,12.8 14.9,11.2 14.9,14.1C14.9,15.5 13.6,16.2 12,16.2C10.7,16.2 9.5,15.8 9,14.7M12,6V7.8M12,16.2V18"),
        ["harvest"] = P("M12,21V10.4M12,16.4C12,13 9.4,11.4 5.2,11.4C5.2,15.2 7.8,16.8 12,16.4zM12,14.4C12,11 14.6,9.4 18.8,9.4C18.8,13.2 16.2,14.8 12,14.4zM12,10.4C9.6,8.6 9.6,5.2 12,2.8C14.4,5.2 14.4,8.6 12,10.4z"),
        ["play"] = P("M7,4.4L19.4,12L7,19.6z"),
        ["stop"] = P("M7,5.6H17a1.4,1.4 0 0 1 1.4,1.4V17a1.4,1.4 0 0 1 -1.4,1.4H7a1.4,1.4 0 0 1 -1.4,-1.4V7a1.4,1.4 0 0 1 1.4,-1.4z"),
    };

    static Geometry P(string path) => Geometry.Parse(path);

    readonly Geometry _shape;
    readonly bool _solid;

    public Icon(string name, double size = 18, IBrush? color = null)
    {
        (_shape, _solid, Width, Height) = (Shapes[name], name is "play" or "stop", size, size);
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        if (color is not null) TextElement.SetForeground(this, color);
    }

    static Icon() => AffectsRender<Icon>(TextElement.ForegroundProperty);

    public override void Render(DrawingContext g)
    {
        var brush = TextElement.GetForeground(this) ?? C.Text;
        using (g.PushTransform(Matrix.CreateScale(Width / 24, Height / 24)))
            g.DrawGeometry(_solid ? brush : null, _solid ? null : new Pen(brush, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), _shape);
    }
}
