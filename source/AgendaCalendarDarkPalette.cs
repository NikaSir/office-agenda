using System.Windows.Media;
using static OutlookAgenda.AgendaDayView;

namespace OutlookAgenda;

internal static class AgendaCalendarDarkPalette
{
    private const uint CardRgb = 0x29313A;
    private const uint InkRgb = 0xF3F4F6;

    internal static readonly Brush Canvas = Color(0xFF171C23);
    internal static readonly Brush Surface = Color(0xFF20262E);
    internal static readonly Brush Card = Color(0xFF000000 | CardRgb);
    internal static readonly Brush Ink = Color(0xFF000000 | InkRgb);
    internal static readonly Brush Secondary = Color(0xFFB9C1CB);
    internal static readonly Brush Accent = Color(0xFF8ACBF4);
    internal static readonly Brush Focus = Color(0xFFF5C443);
    internal static readonly Brush Conflict = Color(0xFFFFB59A);
    internal static readonly Brush Border = Color(0xFF596675);
    internal static readonly Brush HoverBorder = Color(0xFF8797A7);
    internal static readonly Brush Hover = Color(0xFF353F4B);
    internal static readonly Brush Active = Color(0xFF254058);
    internal static readonly Brush ElapsedInk = Color(0xFFB4BDC8);
    internal static readonly Brush ElapsedStripe = Color(0xFF84909F);
    internal static readonly Brush MinorTick = Color(0xFF394552);
    internal static readonly Brush NonWorkingRuler = Color(0xFF303A46);
    internal static readonly Brush NonWorkingSchedule = Color(0xBF252F3B);
    internal static readonly Brush LunchRuler = Color(0xFF54442B);
    internal static readonly Brush Lunch = Color(0xFF413521);
    private static readonly Brush Now = Color(0xFFFF8B94);
    private static readonly Brush Elapsed = Color(0xFF252930);
    private static readonly Brush ElapsedHover = Color(0xFF31353C);
    private static readonly Brush ElapsedBorder = Color(0xFF515A66);

    internal static Brush NowMarker(bool nikaS) => nikaS ? Now : Accent;

    internal static Brush ElapsedFill(bool hover) => hover ? ElapsedHover : Elapsed;

    internal static Brush CardBorder(bool focused, bool elapsed, bool active, bool hover) => focused ? Focus
        : elapsed ? ElapsedBorder : active ? Accent : hover ? HoverBorder : Border;

    // Keep dark category tints readable with light text, and dark category colors visible on the stripe.
    internal static Brush CategoryFill(uint rgb) => Color(Blend(CardRgb, rgb, 14));

    internal static Brush CategoryStripe(uint rgb) => Color(Blend(rgb, InkRgb, 58));

    private static uint Blend(uint first, uint second, uint secondPercent)
    {
        uint BlendChannel(int shift) => (((first >> shift) & 0xFF) * (100 - secondPercent)
            + ((second >> shift) & 0xFF) * secondPercent) / 100;

        return 0xFF000000 | (BlendChannel(16) << 16) | (BlendChannel(8) << 8) | BlendChannel(0);
    }
}
