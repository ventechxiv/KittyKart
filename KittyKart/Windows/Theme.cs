using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace KittyKart.Windows;

/// <summary>Colours for the whole window. Add a new one here and to <see cref="ThemeName"/>.</summary>
public sealed record Theme(string Label, Vector4 Back, Vector4 Card, Vector4 Text, Vector4 Soft, Vector4 Accent, Vector4 AccentHover, Vector4 OnAccent, Vector4 Field, Vector4 Title)
{
    private static readonly Theme Strawberry = new("Strawberry milk", Hex(0xFFF3F1), Hex(0xFFFFFF), Hex(0x5B3A3F), Hex(0x8F6A70), Hex(0xF7A8B8), Hex(0xFBBFCB), Hex(0x4A2630), Hex(0xFBE1E1), Hex(0xF7A8B8));
    private static readonly Theme Matcha = new("Matcha cat", Hex(0xF2F6E9), Hex(0xFFFFFF), Hex(0x3C4A33), Hex(0x66755B), Hex(0xAFCB8C), Hex(0xC1D9A2), Hex(0x2A381F), Hex(0xE0EACF), Hex(0xAFCB8C));
    private static readonly Theme Midnight = new("Midnight zoomies", Hex(0x1E1B2E), Hex(0x2B2740), Hex(0xF1EAFB), Hex(0xB3A8CC), Hex(0xB79AF0), Hex(0xC9B2F7), Hex(0x1E1533), Hex(0x3A3455), Hex(0x473D6B));
    private static readonly Theme Blueberry = new("Blueberry cream", Hex(0xEFF5FC), Hex(0xFFFFFF), Hex(0x2F415A), Hex(0x5F7490), Hex(0x9CC3EE), Hex(0xB5D3F4), Hex(0x1C304A), Hex(0xDCE9F7), Hex(0x9CC3EE));
    private static readonly Theme Lavender = new("Lavender nap", Hex(0xF6F1FC), Hex(0xFFFFFF), Hex(0x463A5E), Hex(0x75678F), Hex(0xC5AEEB), Hex(0xD4C3F1), Hex(0x2F2348), Hex(0xE9DFF6), Hex(0xC5AEEB));
    private static readonly Theme Peach = new("Peach tea", Hex(0xFFF5EA), Hex(0xFFFFFF), Hex(0x5C4030), Hex(0x8C6A55), Hex(0xF9BC8F), Hex(0xFBCDAA), Hex(0x4A2C18), Hex(0xFCE6D2), Hex(0xF9BC8F));
    private static readonly Theme Cocoa = new("Cocoa night", Hex(0x2A201C), Hex(0x3A2D27), Hex(0xF8ECE2), Hex(0xC9B2A2), Hex(0xE5A884), Hex(0xEFBDA0), Hex(0x2F1B10), Hex(0x4D3C34), Hex(0x5E4338));

    public static Theme Of(ThemeName name) => name switch
    {
        ThemeName.MatchaCat => Matcha,
        ThemeName.MidnightZoomies => Midnight,
        ThemeName.BlueberryCream => Blueberry,
        ThemeName.LavenderNap => Lavender,
        ThemeName.PeachTea => Peach,
        ThemeName.CocoaNight => Cocoa,
        _ => Strawberry,
    };

    public static Vector4 Hex(uint rgb, float alpha = 1f) =>
        new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, alpha);

    public ImRaii.ColorDisposable PushColors() => ImRaii
        .PushColor(ImGuiCol.WindowBg, this.Back)
        .Push(ImGuiCol.PopupBg, this.Card)
        .Push(ImGuiCol.Border, this.Accent)
        .Push(ImGuiCol.TitleBg, this.Title)
        .Push(ImGuiCol.TitleBgActive, this.Title)
        .Push(ImGuiCol.TitleBgCollapsed, this.Title)
        .Push(ImGuiCol.Text, this.Text)
        .Push(ImGuiCol.TextDisabled, this.Soft)
        .Push(ImGuiCol.FrameBg, this.Field)
        .Push(ImGuiCol.FrameBgHovered, this.AccentHover)
        .Push(ImGuiCol.FrameBgActive, this.AccentHover)
        .Push(ImGuiCol.Button, this.Field)
        .Push(ImGuiCol.ButtonHovered, this.AccentHover)
        .Push(ImGuiCol.ButtonActive, this.Accent)
        .Push(ImGuiCol.Header, this.Field)
        .Push(ImGuiCol.HeaderHovered, this.AccentHover)
        .Push(ImGuiCol.HeaderActive, this.Accent)
        .Push(ImGuiCol.CheckMark, this.Text)
        .Push(ImGuiCol.Separator, this.Field)
        .Push(ImGuiCol.ScrollbarBg, this.Back)
        .Push(ImGuiCol.ScrollbarGrab, this.Accent)
        .Push(ImGuiCol.ScrollbarGrabHovered, this.AccentHover)
        .Push(ImGuiCol.ScrollbarGrabActive, this.AccentHover)
        .Push(ImGuiCol.ResizeGrip, this.Accent)
        .Push(ImGuiCol.ResizeGripHovered, this.AccentHover)
        .Push(ImGuiCol.ResizeGripActive, this.AccentHover);

    public static ImRaii.StyleDisposable PushShapes(float scale) => ImRaii
        .PushStyle(ImGuiStyleVar.WindowRounding, 14 * scale)
        .Push(ImGuiStyleVar.FrameRounding, 9 * scale)
        .Push(ImGuiStyleVar.PopupRounding, 10 * scale)
        .Push(ImGuiStyleVar.ScrollbarRounding, 9 * scale)
        .Push(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale)
        .Push(ImGuiStyleVar.FramePadding, new Vector2(9, 5) * scale)
        .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7) * scale);
}
