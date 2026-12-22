using System.Windows.Media;

namespace Darkshot;

/// <summary>
/// Line icons on a 24x24 grid, drawn with a 2px stroke. Shapes from Lucide (https://lucide.dev, ISC license,
/// see LICENSES.md), except Step, Stamp, Pixelate and Scroll, which are ours.
/// </summary>
public static class Icons
{
    public static readonly Geometry Select = Make("M4.037 4.688a.495 .495 0 0 1 .651 -.651l16 6.5a.5 .5 0 0 1 -.063 .947l-6.124 1.58a2 2 0 0 0 -1.438 1.435l-1.579 6.126a.5 .5 0 0 1 -.947 .063z");
    public static readonly Geometry Arrow = Make("M13 5H19V11 M19 5L5 19");
    public static readonly Geometry Box = Make("M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-12a2 2 0 0 1 2 -2z");
    public static readonly Geometry Line = Make("M20 4 4 20");
    public static readonly Geometry Pen = Make("M21.174 6.812a1 1 0 0 0 -3.986 -3.987L3.842 16.174a2 2 0 0 0 -.5 .83l-1.321 4.352a.5 .5 0 0 0 .623 .622l4.353 -1.32a2 2 0 0 0 .83 -.497z M15 5l4 4");
    public static readonly Geometry Highlighter = Make("M9 11l-6 6v3h9l3 -3 M22 12l-4.6 4.6a2 2 0 0 1 -2.8 0l-5.2 -5.2a2 2 0 0 1 0 -2.8L14 4");
    public static readonly Geometry Text = Make("M4 7V4H20V7 M9 20H15 M12 4V20");
    public static readonly Geometry Step = Make("M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0 M9.8 9.2 12.6 7.2V17");
    public static readonly Geometry Stamp = Make("M12 2.80L14.53 9.32 21.51 9.71 16.09 14.13 17.88 20.89 12 17.10 6.12 20.89 7.91 14.13 2.49 9.71 9.47 9.32z");
    public static readonly Geometry Pixelate = Make("M4 4h2v2h-2z M18 4h2v2h-2z M11 11h2v2h-2z M4 18h2v2h-2z M18 18h2v2h-2z M11 4h.01 M4 11h.01 M20 13h.01 M13 20h.01");
    public static readonly Geometry Undo = Make("M9 14 4 9l5 -5 M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5a5.5 5.5 0 0 1 -5.5 5.5H11");
    public static readonly Geometry Redo = Make("M15 14l5 -5 -5 -5 M20 9H9.5A5.5 5.5 0 0 0 4 14.5A5.5 5.5 0 0 0 9.5 20H13");
    public static readonly Geometry Scroll = Make("M5 3.5H19 M6.5 8.5l5.5 5.5 5.5 -5.5 M6.5 15l5.5 5.5 5.5 -5.5");
    public static readonly Geometry Record = Make("M16 13l5.223 3.482a.5 .5 0 0 0 .777 -.416V7.87a.5 .5 0 0 0 -.752 -.432L16 10.5 M4 6h10a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2z");
    public static readonly Geometry GrabText = Make("M3 7V5a2 2 0 0 1 2 -2h2 M17 3h2a2 2 0 0 1 2 2v2 M21 17v2a2 2 0 0 1 -2 2h-2 M7 21H5a2 2 0 0 1 -2 -2v-2 M7 8h8 M7 12h10 M7 16h6");
    public static readonly Geometry Path = Make("M10 13a5 5 0 0 0 7.54 .54l3 -3a5 5 0 0 0 -7.07 -7.07l-1.72 1.71 M14 11a5 5 0 0 0 -7.54 -.54l-3 3a5 5 0 0 0 7.07 7.07l1.71 -1.71");
    public static readonly Geometry Save = Make("M15.2 3a2 2 0 0 1 1.4 .6l3.8 3.8a2 2 0 0 1 .6 1.4V19a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2V5a2 2 0 0 1 2 -2z M17 21v-7a1 1 0 0 0 -1 -1H8a1 1 0 0 0 -1 1v7 M7 3v4a1 1 0 0 0 1 1h7");
    public static readonly Geometry Copy = Make("M10 8h10a2 2 0 0 1 2 2v10a2 2 0 0 1 -2 2h-10a2 2 0 0 1 -2 -2v-10a2 2 0 0 1 2 -2z M4 16c-1.1 0 -2 -.9 -2 -2V4c0 -1.1 .9 -2 2 -2h10c1.1 0 2 .9 2 2");
    public static readonly Geometry Close = Make("M18 6 6 18 M6 6l12 12");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
