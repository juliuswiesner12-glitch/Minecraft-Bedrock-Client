#include "ui/Style.h"

#include "core/AppSettings.h"

#include <windows.h>

#include <string>

namespace bc::ui
{
    namespace
    {
        ImVec4 g_accent(0.239f, 0.863f, 0.518f, 1.0f); // #3DDC84 – Standard der App

        // Liest "accentColor": "#RRGGBB" aus %AppData%\BedrockClient\settings.json.
        // Klappt es nicht, bleibt das Standard-Grün.
        // (Früher wurde hier nach "AccentColor" gesucht – die App schreibt den Namen aber klein,
        //  deshalb blieb das Menü immer grün. app::ReadSetting ignoriert Groß-/Kleinschreibung.)
        void LoadAccentFromAppSettings()
        {
            const std::string value = app::ReadSetting("accentColor");
            if (value.size() != 7 || value[0] != '#')
                return;

            try
            {
                const unsigned long rgb = std::stoul(value.substr(1, 6), nullptr, 16);

                g_accent = ImVec4(((rgb >> 16) & 0xFF) / 255.0f, ((rgb >> 8) & 0xFF) / 255.0f, (rgb & 0xFF) / 255.0f, 1.0f);
            }
            catch (...)
            {
            }
        }

        ImVec4 WithAlpha(ImVec4 color, float alpha) { return ImVec4(color.x, color.y, color.z, alpha); }

        ImVec4 Hex(unsigned rgb, float alpha = 1.0f)
        {
            return ImVec4(((rgb >> 16) & 0xFF) / 255.0f, ((rgb >> 8) & 0xFF) / 255.0f, (rgb & 0xFF) / 255.0f, alpha);
        }
    }

    ImVec4 Accent() { return g_accent; }

    void ApplyStyle()
    {
        LoadAccentFromAppSettings();

        ImGuiIO& io = ImGui::GetIO();
        // Segoe UI, wie in der App. Falls nicht vorhanden: ImGui-Standardschrift.
        if (GetFileAttributesW(L"C:\\Windows\\Fonts\\segoeui.ttf") != INVALID_FILE_ATTRIBUTES)
            io.Fonts->AddFontFromFileTTF("C:\\Windows\\Fonts\\segoeui.ttf", 18.0f);
        else
            io.Fonts->AddFontDefault();

        ImGuiStyle& style = ImGui::GetStyle();
        style.FontSizeBase = 18.0f;
        style.WindowRounding = 10.0f;
        style.ChildRounding = 8.0f;
        style.FrameRounding = 6.0f;
        style.GrabRounding = 6.0f;
        style.PopupRounding = 6.0f;
        style.WindowPadding = ImVec2(16, 14);
        style.FramePadding = ImVec2(10, 6);
        style.ItemSpacing = ImVec2(10, 8);
        style.WindowBorderSize = 1.0f;
        style.FrameBorderSize = 0.0f;
        style.WindowTitleAlign = ImVec2(0.0f, 0.5f);

        // Farben aus der Palette "Dark" der App (siehe BedrockClient.UI/Themes/Palettes/Dark.xaml).
        ImVec4* c = style.Colors;
        c[ImGuiCol_Text] = Hex(0xE8EAED);
        c[ImGuiCol_TextDisabled] = Hex(0x6B7280);
        c[ImGuiCol_WindowBg] = Hex(0x121418, 0.97f);
        c[ImGuiCol_ChildBg] = Hex(0x1A1D23);
        c[ImGuiCol_PopupBg] = Hex(0x1A1D23);
        c[ImGuiCol_Border] = Hex(0x2E333D);
        c[ImGuiCol_FrameBg] = Hex(0x22262E);
        c[ImGuiCol_FrameBgHovered] = Hex(0x2A2F38);
        c[ImGuiCol_FrameBgActive] = Hex(0x2A2F38);
        c[ImGuiCol_TitleBg] = Hex(0x0D0F12);
        c[ImGuiCol_TitleBgActive] = Hex(0x0D0F12);
        c[ImGuiCol_CheckMark] = g_accent;
        c[ImGuiCol_SliderGrab] = g_accent;
        c[ImGuiCol_SliderGrabActive] = g_accent;
        c[ImGuiCol_Button] = Hex(0x22262E);
        c[ImGuiCol_ButtonHovered] = Hex(0x2A2F38);
        c[ImGuiCol_ButtonActive] = WithAlpha(g_accent, 0.4f);
        c[ImGuiCol_Header] = WithAlpha(g_accent, 0.2f);
        c[ImGuiCol_HeaderHovered] = WithAlpha(g_accent, 0.3f);
        c[ImGuiCol_HeaderActive] = WithAlpha(g_accent, 0.4f);
        c[ImGuiCol_Separator] = Hex(0x2E333D);
        c[ImGuiCol_ScrollbarBg] = Hex(0x121418);
        c[ImGuiCol_ScrollbarGrab] = Hex(0x2E333D);
    }
}
