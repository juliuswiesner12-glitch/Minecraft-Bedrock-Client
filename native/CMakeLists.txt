# ---------------------------------------------------------------------------
# BedrockClient.Mods – die native DLL, die in Minecraft geladen wird.
#
# Bauen (Windows, Visual Studio 2022/2026 mit "Desktopentwicklung mit C++"):
#   cmake -S native -B native/build -A x64
#   cmake --build native/build --config Release
#
# Ergebnis: native/build/bin/Release/BedrockClient.Mods.dll
# Die WPF-App kopiert die Datei beim Bauen automatisch in ihren Ordner "mods".
# ---------------------------------------------------------------------------
cmake_minimum_required(VERSION 3.24)
project(BedrockClientMods LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(NOT WIN32)
    message(FATAL_ERROR "Die Mod-DLL kann nur für Windows gebaut werden.")
endif()

if(NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "Bitte als 64-Bit bauen (cmake ... -A x64). Minecraft ist ein 64-Bit-Programm.")
endif()

# --- Fremdbibliotheken ------------------------------------------------------
# Beide werden beim ersten Bauen automatisch von GitHub geladen, in fest
# angegebenen Versionen. So baut jeder Rechner mit exakt demselben Code.
# SOURCE_SUBDIR zeigt absichtlich auf einen Ordner, den es nicht gibt:
# Wir wollen nur den Quellcode, nicht die CMake-Dateien der Bibliotheken.
include(FetchContent)

FetchContent_Declare(imgui
    GIT_REPOSITORY https://github.com/ocornut/imgui.git
    GIT_TAG        v1.93.1
    GIT_SHALLOW    TRUE
    SOURCE_SUBDIR  _none)

FetchContent_Declare(minhook
    GIT_REPOSITORY https://github.com/TsudaKageyu/minhook.git
    GIT_TAG        v1.3.4
    GIT_SHALLOW    TRUE
    SOURCE_SUBDIR  _none)

FetchContent_MakeAvailable(imgui minhook)

# Dear ImGui: Oberfläche im Spiel (Fenster, Buttons, Schalter).
add_library(imgui STATIC
    ${imgui_SOURCE_DIR}/imgui.cpp
    ${imgui_SOURCE_DIR}/imgui_draw.cpp
    ${imgui_SOURCE_DIR}/imgui_tables.cpp
    ${imgui_SOURCE_DIR}/imgui_widgets.cpp
    ${imgui_SOURCE_DIR}/backends/imgui_impl_win32.cpp
    ${imgui_SOURCE_DIR}/backends/imgui_impl_dx11.cpp)
target_include_directories(imgui PUBLIC ${imgui_SOURCE_DIR} ${imgui_SOURCE_DIR}/backends)
# Keine imgui.ini im Minecraft-Ordner anlegen – wir speichern unsere Einstellungen selbst.
target_compile_definitions(imgui PUBLIC IMGUI_DISABLE_OBSOLETE_FUNCTIONS)

# MinHook: leitet Funktionsaufrufe (z. B. "Bild anzeigen") auf unseren Code um.
add_library(minhook STATIC
    ${minhook_SOURCE_DIR}/src/buffer.c
    ${minhook_SOURCE_DIR}/src/hook.c
    ${minhook_SOURCE_DIR}/src/trampoline.c
    ${minhook_SOURCE_DIR}/src/hde/hde64.c)
target_include_directories(minhook PUBLIC ${minhook_SOURCE_DIR}/include)

# --- Unsere DLL ---------------------------------------------------------------
add_library(BedrockClientMods SHARED
    src/dllmain.cpp
    src/core/AppSettings.cpp
    src/core/Log.cpp
    src/core/Config.cpp
    src/core/Paths.cpp
    src/game/GameHooks.cpp
    src/game/GameVersion.cpp
    src/game/OptionDiscovery.cpp
    src/game/Packets.cpp
    src/game/Signatures.cpp
    src/hooks/RenderHook.cpp
    src/hooks/InputBlock.cpp
    src/hooks/GameInputHook.cpp
    src/hooks/InputHook.cpp
    src/mods/ModManager.cpp
    src/mods/ClockHud.cpp
    src/mods/ColorFilter.cpp
    src/mods/CpsCounter.cpp
    src/mods/Crosshair.cpp
    src/mods/Keystrokes.cpp
    src/mods/FpsCounter.cpp
    src/mods/Fullbright.cpp
    src/mods/MenuButton.cpp
    src/mods/SessionTimer.cpp
    src/mods/Zoom.cpp
    src/render/GameImage.cpp
    src/replay/PacketDiagnostics.cpp
    src/replay/ReplayPlayer.cpp
    src/ui/DiscoveryPanel.cpp
    src/ui/Lang.cpp
    src/ui/ReplayPage.cpp
    src/ui/ModMenu.cpp
    src/ui/Style.cpp
    src/ui/Widgets.cpp)

set_target_properties(BedrockClientMods PROPERTIES
    OUTPUT_NAME "BedrockClient.Mods"
    PREFIX ""
    RUNTIME_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}/bin
    # Statische C++-Laufzeit: Die DLL braucht keine zusätzlichen Visual-C++-Dateien auf dem PC.
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
set_target_properties(imgui minhook PROPERTIES
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

target_include_directories(BedrockClientMods PRIVATE src)
target_compile_definitions(BedrockClientMods PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE)
target_link_libraries(BedrockClientMods PRIVATE imgui minhook d3d11 dxgi d3dcompiler dwmapi shell32 user32 ole32 oleaut32 uuid version)

if(MSVC)
    target_compile_options(BedrockClientMods PRIVATE /W4 /permissive- /utf-8)
else()
    # Nur für Testbauten mit MinGW gedacht; offiziell wird mit Visual Studio gebaut.
    target_compile_options(BedrockClientMods PRIVATE -Wall -Wextra -Wno-cast-function-type)
    target_link_options(BedrockClientMods PRIVATE -static)
endif()
