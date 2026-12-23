using LocalExile.Client.Sdk.Engine;

namespace StashAffinities.Client;

/// <summary>How the editor looks: the game's own font (Fontin, read from the client's files), Everforest's hard dark colours,
/// square corners, and the few controls the overlay has no ready form of.</summary>
public sealed class Theme(IOverlayService? overlay)
{
    const string FontFolder = "Art/2DArt/Fonts/";
    const float TextSize = 21, HeadingSize = 23;

    // Everforest Dark, hard contrast.
    public static readonly uint Dim = Rgb(0x1E2326), Bg0 = Rgb(0x272E33), Bg1 = Rgb(0x2E383C), Bg2 = Rgb(0x374145), Bg3 = Rgb(0x414B50), Bg4 = Rgb(0x495156), Bg5 = Rgb(0x4F5B58),
        BgRed = Rgb(0x493B40), BgGreen = Rgb(0x3C4841), BgVisual = Rgb(0x4C3743),
        Text = Rgb(0xD3C6AA), Grey = Rgb(0x9DA9A0), DarkGrey = Rgb(0x7A8478), Red = Rgb(0xE67E80), Orange = Rgb(0xE69875), Yellow = Rgb(0xDBBC7F), Green = Rgb(0xA7C080), Aqua = Rgb(0x83C092);
    const uint Clear = 0;

    static uint Rgb(int rgb) => OverlayColors.Rgba((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    static readonly (OverlayStyleColor Of, uint Colour)[] Colours =
    [
        // The title is drawn in the text's colour; Begin puts the text back.
        (OverlayStyleColor.Text, Yellow), (OverlayStyleColor.TextDisabled, Grey), (OverlayStyleColor.WindowBg, Bg0), (OverlayStyleColor.ChildBg, Dim), (OverlayStyleColor.PopupBg, Dim),
        (OverlayStyleColor.Border, Bg4), (OverlayStyleColor.BorderShadow, Clear), (OverlayStyleColor.FrameBg, Bg1), (OverlayStyleColor.FrameBgHovered, Bg2), (OverlayStyleColor.FrameBgActive, Bg3),
        (OverlayStyleColor.TitleBg, Dim), (OverlayStyleColor.TitleBgActive, Dim), (OverlayStyleColor.TitleBgCollapsed, Dim),
        (OverlayStyleColor.ScrollbarBg, Dim), (OverlayStyleColor.ScrollbarGrab, Bg3), (OverlayStyleColor.ScrollbarGrabHovered, Bg5), (OverlayStyleColor.ScrollbarGrabActive, DarkGrey),
        (OverlayStyleColor.CheckMark, Green), (OverlayStyleColor.CheckboxSelectedBg, BgGreen),
        (OverlayStyleColor.Button, Bg2), (OverlayStyleColor.ButtonHovered, Bg4), (OverlayStyleColor.ButtonActive, BgGreen),
        (OverlayStyleColor.Header, BgGreen), (OverlayStyleColor.HeaderHovered, Bg2), (OverlayStyleColor.HeaderActive, Bg3),
        (OverlayStyleColor.Separator, Bg5), (OverlayStyleColor.SeparatorHovered, Yellow), (OverlayStyleColor.SeparatorActive, Yellow),
        (OverlayStyleColor.ResizeGrip, Bg3), (OverlayStyleColor.ResizeGripHovered, Bg5), (OverlayStyleColor.ResizeGripActive, Yellow), (OverlayStyleColor.InputTextCursor, Text),
        (OverlayStyleColor.TableHeaderBg, Bg1), (OverlayStyleColor.TableBorderStrong, Bg4), (OverlayStyleColor.TableBorderLight, Bg2), (OverlayStyleColor.TableRowBg, Clear), (OverlayStyleColor.TableRowBgAlt, Clear),
        (OverlayStyleColor.TextSelectedBg, BgVisual), (OverlayStyleColor.NavCursor, Yellow),
    ];

    static readonly OverlayStyleVar[] Square =
    [
        OverlayStyleVar.WindowRounding, OverlayStyleVar.ChildRounding, OverlayStyleVar.FrameRounding, OverlayStyleVar.PopupRounding,
        OverlayStyleVar.ScrollbarRounding, OverlayStyleVar.GrabRounding, OverlayStyleVar.SelectableRounding, OverlayStyleVar.MenuItemRounding,
    ];

    static readonly (OverlayStyleVar Of, float X, float Y)[] Spaces =
    [
        (OverlayStyleVar.WindowPadding, 14, 12), (OverlayStyleVar.FramePadding, 10, 5), (OverlayStyleVar.ItemSpacing, 8, 8), (OverlayStyleVar.ItemInnerSpacing, 8, 6),
        (OverlayStyleVar.CellPadding, 6, 4), (OverlayStyleVar.SeparatorTextPadding, 0, 4),
    ];

    readonly Face _text = new(overlay, "fontin-regular.ttf", "iiii", "WWWW"), _heading = new(overlay, "fontin-smallcaps.ttf", "iiiii", "WWWWW");

    /// <summary>One of the game's fonts. A handle only says that the font was sent: the frame it went with can be dropped before it is
    /// drawn, and the overlay's own font is used then. That one has all letters equally wide, so two texts tell.</summary>
    sealed class Face(IOverlayService? overlay, string file, string thin, string wide)
    {
        // Frames for the font to arrive and its sizes to come back.
        const int Patience = 40, MostTries = 6;
        OverlayFontHandle _font;
        int _tries, _frames;
        bool _there;

        public OverlayFontHandle Handle => _font;

        public void Watch(IOverlayDraw d)
        {
            if (_there || overlay is null) return;
            if (_tries > 0)
            {
                d.PushFont(_font, TextSize);
                bool even = Math.Abs(d.CalcTextSize(thin).X - d.CalcTextSize(wide).X) < 1;
                d.PopFont();
                if (++_frames < Patience) return;
                if (_font.IsValid && !even) { _there = true; return; }
                if (_tries >= MostTries) return;
            }
            (_frames, _tries) = (0, _tries + 1);
            try
            {
                if (_font.IsValid) overlay.DestroyFont(_font);
                _font = default;
                _font = overlay.LoadFontFromFile(FontFolder + file, TextSize);
            }
            catch (Exception) { }
        }
    }

    /// <summary>Before the window is begun. Without the game's font the overlay's own is used, as large.</summary>
    public void Push(IOverlayDraw d, float s)
    {
        foreach (var (of, colour) in Colours) d.PushStyleColor(of, colour);
        foreach (var of in Square) d.PushStyleVar(of, 0);
        foreach (var (of, x, y) in Spaces) d.PushStyleVar(of, x * s, y * s);
        d.PushStyleVar(OverlayStyleVar.FrameBorderSize, 1);
        d.PushStyleVar(OverlayStyleVar.WindowBorderSize, 1);
        // A small scale rounds this one to nothing, and the padding goes with it.
        d.PushStyleVar(OverlayStyleVar.ChildBorderSize, 1);
        d.PushStyleVar(OverlayStyleVar.PopupBorderSize, 1);
        d.PushStyleVar(OverlayStyleVar.ScrollbarSize, 14 * s);
        d.PushStyleVar(OverlayStyleVar.WindowTitleAlign, 0.5f, 0.5f);
        d.PushStyleVar(OverlayStyleVar.SeparatorTextBorderSize, 1);
        d.PushStyleVar(OverlayStyleVar.SeparatorTextAlign, 0.5f, 0.5f);
        // While the overlay's own font is the current one: it stands in for one that is missing.
        _text.Watch(d);
        _heading.Watch(d);
        d.PushFont(_heading.Handle, HeadingSize);
    }

    public void Pop(IOverlayDraw d)
    {
        d.PopFont();
        d.PopStyleVar(Square.Length + Spaces.Length + 8);
        d.PopStyleColor(Colours.Length);
    }

    /// <summary>Inside the window, whose title has the heading's font and colour.</summary>
    public void Begin(IOverlayDraw d)
    {
        d.PushFont(_text.Handle, TextSize);
        d.PushStyleColor(OverlayStyleColor.Text, Text);
    }

    public void End(IOverlayDraw d)
    {
        d.PopStyleColor();
        d.PopFont();
    }

    public void Heading(IOverlayDraw d, string text)
    {
        d.Spacing();
        d.PushFont(_heading.Handle, HeadingSize);
        d.PushStyleColor(OverlayStyleColor.Text, Yellow);
        d.SeparatorText(text);
        d.PopStyleColor();
        d.PopFont();
    }

    public void Group(IOverlayDraw d, string text)
    {
        d.PushFont(_heading.Handle, TextSize);
        d.TextColored(Yellow, text);
        d.PopFont();
    }

    /// <summary>Text as high as the boxes and buttons beside it, so that they share a line: plain text ahead of one sits too high.</summary>
    public static void Label(IOverlayDraw d, string text, string id, uint colour)
    {
        d.PushStyleColor(OverlayStyleColor.Text, colour);
        foreach (var of in (ReadOnlySpan<OverlayStyleColor>)[OverlayStyleColor.Button, OverlayStyleColor.ButtonHovered, OverlayStyleColor.ButtonActive, OverlayStyleColor.Border]) d.PushStyleColor(of, Clear);
        d.PushStyleVar(OverlayStyleVar.FramePadding, 0, 5 * Math.Max(0.5f, d.Scale));
        d.Button($"{Editor.Plain(text)}###{id}");
        d.PopStyleVar();
        d.PopStyleColor(5);
    }

    /// <summary>The button that does what the row or page is for.</summary>
    public static bool Main(IOverlayDraw d, string label, float width = 0) => Coloured(d, label, width, Green, BgGreen);

    /// <summary>A button that takes something away.</summary>
    public static bool Danger(IOverlayDraw d, string label, float width = 0) => Coloured(d, label, width, Red, Bg2);

    static bool Coloured(IOverlayDraw d, string label, float width, uint text, uint back)
    {
        d.PushStyleColor(OverlayStyleColor.Text, text);
        d.PushStyleColor(OverlayStyleColor.Button, back);
        d.PushStyleColor(OverlayStyleColor.ButtonHovered, text == Red ? BgRed : Bg5);
        bool clicked = d.Button(label, width);
        d.PopStyleColor(3);
        return clicked;
    }

    public static void Help(IOverlayDraw d, string text)
    {
        if (text.Length == 0 || !d.IsItemHovered()) return;
        d.BeginTooltip();
        d.Text(Wrapped(text, 70));
        d.EndTooltip();
    }

    // A tooltip is as wide as its longest line.
    public static string Wrapped(string text, int width)
    {
        var lines = new System.Text.StringBuilder();
        foreach (string line in text.Split('\n'))
        {
            int at = 0;
            foreach (string word in line.Split(' '))
            {
                if (at > 0 && at + word.Length >= width) { lines.Append('\n'); at = 0; }
                if (at > 0) { lines.Append(' '); at++; }
                lines.Append(word);
                at += word.Length;
            }
            lines.Append('\n');
        }
        return lines.ToString().TrimEnd('\n');
    }
}
