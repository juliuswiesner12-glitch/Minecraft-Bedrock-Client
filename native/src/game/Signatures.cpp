#include "game/Signatures.h"

#include "core/Log.h"
#include "core/Paths.h"

#include <windows.h>

#include <cstring>
#include <fstream>
#include <map>
#include <optional>
#include <vector>

namespace bc::game
{
    namespace
    {
        // -------------------------------------------------------------------
        // Eingebaute Signaturen, neueste zuerst.
        //
        // Quelle: öffentlich bekannte Muster aus der Bedrock-Modding-Szene
        // (u. a. das Open-Source-Projekt Flarial, flarialmc/dll-oss). Es sind
        // nur Byte-Muster aus Minecraft selbst, kein fremder Code.
        // Sie stammen von Minecraft 1.21.1xx bis 26.0, die für 1.26.70 direkt aus
        // der Minecraft.Windows.exe (nur gelesen) ermittelt. Ob sie zur installierten
        // Version passen, zeigt erst der Test – deshalb die Prüfung "genau einmal".
        // -------------------------------------------------------------------
        const std::map<std::string, std::vector<std::string>>& BuiltIn()
        {
            static const std::map<std::string, std::vector<std::string>> table = {
                // float Options::getGamma(Options*) – liefert die Helligkeit (0.0 – 1.0).
                {"Options::getGamma",
                 {
                     // 1.26.70 (mit Clang gebaut). Selbst aus Minecraft.Windows.exe ermittelt:
                     // Einstellung Nr. 0x32 = "gfx_gamma".
                     "48 83 EC 38 48 8B 05 ? ? ? ? 48 31 E0 48 89 44 24 30 48 8B 01 48 8B 40 08 48 8D 54 24 28 41 B8 "
                     "32 00 00 00 FF 15",
                     "48 83 EC 28 48 8B 01 48 8D 54 24 30 41 B8 36 00 00 00", // 1.21.130 – 26.0
                     "48 83 EC 28 48 8B 01 48 8D 54 24 30 41 B8 34 00 00 00", // 1.21.110 – 1.21.120
                 }},
                // float LevelRendererPlayer::getFov(LevelRendererPlayer*, float, void*, void*)
                // – liefert das Sichtfeld in Grad. Für die Hand wird sie mit genau 70 aufgerufen.
                {"LevelRendererPlayer::getFov",
                 {
                     // 1.26.70: erkennbar an den Konstanten 70/60/120/130 und Einstellung Nr. 0x2F
                     // ("gfx_field_of_view"). Parameter: this, partialTicks (float), applyEffects (bool).
                     "56 57 53 48 83 EC 60 44 0F 29 44 24 50 0F 29 7C 24 40 0F 29 74 24 30 44 89 C3 0F 28 F1 48 89 CE "
                     "45 84 C0 0F 84 ? ? ? ? 48 8B 86 ? ? ? ? 48 8B 88 ? ? ? ? 48 8B 01 48 8B 80 ? ? ? ? 48 8D 54 24 ? "
                     "41 B8 2F 00 00 00",
                     "4C 8B DC 53 48 83 EC ? 0F 29 74 24",                                   // 1.21.120 – 26.0
                     "48 8B ? 48 89 ? ? 48 89 ? ? 57 48 81 EC ? ? ? ? 0F 29 ? ? 0F 29 ? ? 44 0F ? ? ? 44 0F ? ? "
                     "? 48 8B ? ? ? ? ? 48 33 ? 48 89 ? ? ? 41 0F", // ältere 1.21.x
                 }},
                // static std::shared_ptr<Packet> MinecraftPackets::createPacket(MinecraftPacketIds id)
                // – erzeugt ein leeres Paket jeder Art (Grundlage der Replay-Aufnahme, siehe Packets.h).
                {"MinecraftPackets::createPacket",
                 {
                     // 1.26.70 (Clang): selbst aus Minecraft.Windows.exe ermittelt. "cmp edx, 0x170" =
                     // höchste Paketnummer, danach Sprungtabelle mit einem Fall pro Paketart.
                     "56 48 83 EC 20 48 89 CE 81 FA ? ? 00 00 77 ? 89 D0 48 8D 0D ? ? ? ? 48 63 04 81 48 01 C8 FF E0",
                     // ältere 1.21.x (Muster aus Flarial)
                     "48 89 5C 24 ? 48 89 6C 24 ? 48 89 74 24 ? 57 48 83 EC ? 48 8B F9 48 89 4C 24 ? 33 ED 81 FA",
                 }},
            };
            return table;
        }

        // Muster aus signatures.cfg (vom Benutzer). Einmal beim ersten Zugriff gelesen.
        const std::map<std::string, std::vector<std::string>>& UserOverrides()
        {
            static const std::map<std::string, std::vector<std::string>> table = []
            {
                std::map<std::string, std::vector<std::string>> result;
                std::ifstream input(paths::SignatureFile());
                std::string line;
                while (std::getline(input, line))
                {
                    if (line.empty() || line[0] == '#')
                        continue;
                    const auto separator = line.find('=');
                    if (separator == std::string::npos)
                        continue;
                    auto trim = [](std::string text)
                    {
                        const auto first = text.find_first_not_of(" \t\r");
                        const auto last = text.find_last_not_of(" \t\r");
                        return first == std::string::npos ? std::string() : text.substr(first, last - first + 1);
                    };
                    result[trim(line.substr(0, separator))].push_back(trim(line.substr(separator + 1)));
                }
                if (!result.empty())
                    log::Info("signatures.cfg: {} eigene Signatur(en) geladen.", result.size());
                return result;
            }();
            return table;
        }

        // "48 8B ? 01" -> Bytes + Maske. std::nullopt bei Tippfehlern.
        struct Pattern
        {
            std::vector<uint8_t> bytes;
            std::vector<bool> mask; // true = Byte muss passen
        };

        std::optional<Pattern> Parse(const std::string& text)
        {
            Pattern pattern;
            size_t i = 0;
            while (i < text.size())
            {
                if (text[i] == ' ')
                {
                    ++i;
                    continue;
                }
                if (text[i] == '?')
                {
                    pattern.bytes.push_back(0);
                    pattern.mask.push_back(false);
                    while (i < text.size() && text[i] == '?')
                        ++i;
                    continue;
                }
                if (i + 1 >= text.size())
                    return std::nullopt;
                char digits[3] = {text[i], text[i + 1], 0};
                char* end = nullptr;
                const long value = std::strtol(digits, &end, 16);
                if (end != digits + 2)
                    return std::nullopt;
                pattern.bytes.push_back(static_cast<uint8_t>(value));
                pattern.mask.push_back(true);
                i += 2;
            }
            // Ein sinnvolles Muster braucht genug feste Bytes.
            size_t fixed = 0;
            for (bool m : pattern.mask)
                fixed += m ? 1 : 0;
            if (fixed < 8)
                return std::nullopt;
            return pattern;
        }

        struct Range
        {
            const uint8_t* begin;
            const uint8_t* end;
        };

        constexpr DWORD kReadable = PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_READONLY | PAGE_READWRITE |
                                    PAGE_EXECUTE_WRITECOPY | PAGE_WRITECOPY;
        constexpr DWORD kExecutable = PAGE_EXECUTE | PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY;

        // Lesbare Bereiche von Minecraft.exe: Code oder Daten.
        //
        // Wichtig (gelernt bei 1.26.70): Wir richten uns nach dem tatsächlichen
        // Speicherschutz (VirtualQuery), nicht nach den Abschnitts-Kennzeichen in
        // der .exe. Bei 1.26.70 lieferte der alte Weg gar keinen Code, deshalb
        // wurde keine einzige Signatur gefunden.
        std::vector<Range> ReadableRanges(bool code)
        {
            std::vector<Range> result;
            auto* base = reinterpret_cast<const uint8_t*>(GetModuleHandleW(nullptr));
            if (!base)
                return result;
            const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
            if (dos->e_magic != IMAGE_DOS_SIGNATURE)
                return result;
            const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
            if (nt->Signature != IMAGE_NT_SIGNATURE)
                return result;

            const uint8_t* cursor = base;
            const uint8_t* end = base + nt->OptionalHeader.SizeOfImage;
            while (cursor < end)
            {
                MEMORY_BASIC_INFORMATION info{};
                if (!VirtualQuery(cursor, &info, sizeof(info)))
                    break;
                const auto* regionEnd = static_cast<const uint8_t*>(info.BaseAddress) + info.RegionSize;
                if (regionEnd > end)
                    regionEnd = end;
                const bool readable = info.State == MEM_COMMIT && (info.Protect & kReadable) &&
                                      !(info.Protect & (PAGE_GUARD | PAGE_NOACCESS));
                const bool executable = (info.Protect & kExecutable) != 0;
                if (readable && executable == code)
                    result.push_back({cursor, regionEnd});
                cursor = regionEnd;
            }
            return result;
        }

        const std::vector<Range>& CodeRanges()
        {
            static const std::vector<Range> ranges = ReadableRanges(true);
            return ranges;
        }

        const std::vector<Range>& DataRanges()
        {
            static const std::vector<Range> ranges = ReadableRanges(false);
            return ranges;
        }

        size_t Scan(const Pattern& pattern, size_t limit, void** firstMatch, std::vector<void*>* all = nullptr)
        {
            // Ein festes Byte als "Anker" wählen, nach dem wir mit memchr (sehr schnell) springen.
            // Häufige Bytes wie 48 oder CC bremsen, deshalb das erste seltenere nehmen.
            size_t anchor = 0;
            for (size_t i = 0; i < pattern.bytes.size(); ++i)
            {
                if (!pattern.mask[i])
                    continue;
                anchor = i;
                const uint8_t b = pattern.bytes[i];
                if (b != 0x48 && b != 0xCC && b != 0x00 && b != 0x89 && b != 0x8B)
                    break;
            }
            const uint8_t anchorByte = pattern.bytes[anchor];
            const size_t length = pattern.bytes.size();

            size_t count = 0;
            for (const Range& range : CodeRanges())
            {
                if (static_cast<size_t>(range.end - range.begin) < length)
                    continue;
                const uint8_t* last = range.end - length; // letzte mögliche Startposition
                const uint8_t* cursor = range.begin + anchor;
                while (cursor <= last + anchor)
                {
                    cursor = static_cast<const uint8_t*>(
                        std::memchr(cursor, anchorByte, static_cast<size_t>(last + anchor - cursor) + 1));
                    if (!cursor)
                        break;
                    const uint8_t* start = cursor - anchor;
                    bool match = true;
                    for (size_t i = 0; i < length; ++i)
                    {
                        if (pattern.mask[i] && start[i] != pattern.bytes[i])
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match)
                    {
                        if (count == 0 && firstMatch)
                            *firstMatch = const_cast<uint8_t*>(start);
                        if (all)
                            all->push_back(const_cast<uint8_t*>(start));
                        if (++count >= limit)
                            return count;
                    }
                    ++cursor;
                }
            }
            return count;
        }
    }

    size_t CountMatches(const std::string& text, size_t limit, void** firstMatch)
    {
        const auto pattern = Parse(text);
        if (!pattern)
            return 0;
        return Scan(*pattern, limit, firstMatch);
    }

    std::vector<const void*> FindString(const char* text, size_t limit)
    {
        std::vector<const void*> result;
        const size_t length = std::strlen(text) + 1; // mit abschließender 0
        for (const Range& range : DataRanges())
        {
            for (const uint8_t* cursor = range.begin; cursor + length <= range.end; ++cursor)
            {
                cursor = static_cast<const uint8_t*>(
                    std::memchr(cursor, text[0], static_cast<size_t>(range.end - cursor) - length + 1));
                if (!cursor)
                    break;
                if (std::memcmp(cursor, text, length) == 0)
                {
                    result.push_back(cursor);
                    if (result.size() >= limit)
                        return result;
                }
            }
        }
        return result;
    }

    std::vector<const void*> FindRipReferences(const void* target, size_t limit)
    {
        std::vector<const void*> result;
        const auto goal = reinterpret_cast<intptr_t>(target);
        for (const Range& range : CodeRanges())
        {
            // "lea reg, [rip+disp32]": 48/4C 8D modrm(xx000101) disp32 – disp zählt ab dem Befehlsende.
            for (const uint8_t* p = range.begin + 3; p + 4 <= range.end; ++p)
            {
                int32_t disp;
                std::memcpy(&disp, p, sizeof(disp));
                if (reinterpret_cast<intptr_t>(p + 4) + disp != goal)
                    continue;
                if ((p[-3] == 0x48 || p[-3] == 0x4C) && p[-2] == 0x8D && (p[-1] & 0xC7) == 0x05)
                {
                    result.push_back(p - 3);
                    if (result.size() >= limit)
                        return result;
                }
            }
        }
        return result;
    }

    std::vector<const void*> FindPointers(const void* target, size_t limit)
    {
        std::vector<const void*> result;
        const auto goal = reinterpret_cast<uintptr_t>(target);
        for (const Range& range : DataRanges())
        {
            // Zeiger liegen in Bauplänen immer auf 8 Byte ausgerichtet.
            auto first = (reinterpret_cast<uintptr_t>(range.begin) + 7) & ~uintptr_t(7);
            for (auto p = first; p + 8 <= reinterpret_cast<uintptr_t>(range.end); p += 8)
            {
                if (*reinterpret_cast<const uintptr_t*>(p) != goal)
                    continue;
                result.push_back(reinterpret_cast<const void*>(p));
                if (result.size() >= limit)
                    return result;
            }
        }
        return result;
    }

    std::vector<const void*> FindDwords(uint32_t value, size_t limit)
    {
        std::vector<const void*> result;
        for (const Range& range : DataRanges())
        {
            auto first = (reinterpret_cast<uintptr_t>(range.begin) + 3) & ~uintptr_t(3);
            for (auto p = first; p + 4 <= reinterpret_cast<uintptr_t>(range.end); p += 4)
            {
                if (*reinterpret_cast<const uint32_t*>(p) != value)
                    continue;
                result.push_back(reinterpret_cast<const void*>(p));
                if (result.size() >= limit)
                    return result;
            }
        }
        return result;
    }

    std::string DescribeModule()
    {
        std::string text;
        size_t codeBytes = 0, dataBytes = 0;
        for (const Range& r : CodeRanges())
            codeBytes += static_cast<size_t>(r.end - r.begin);
        for (const Range& r : DataRanges())
            dataBytes += static_cast<size_t>(r.end - r.begin);
        text += std::format("Code lesbar: {} Bereiche, {} MB. Daten lesbar: {} Bereiche, {} MB.\n", CodeRanges().size(),
                            codeBytes / (1024 * 1024), DataRanges().size(), dataBytes / (1024 * 1024));

        auto* base = reinterpret_cast<const uint8_t*>(GetModuleHandleW(nullptr));
        const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
        const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
        text += std::format("SizeOfImage {:#x}\n", nt->OptionalHeader.SizeOfImage);
        const IMAGE_SECTION_HEADER* section = IMAGE_FIRST_SECTION(nt);
        for (WORD i = 0; i < nt->FileHeader.NumberOfSections; ++i, ++section)
        {
            char name[9]{};
            std::memcpy(name, section->Name, 8);
            MEMORY_BASIC_INFORMATION info{};
            VirtualQuery(base + section->VirtualAddress, &info, sizeof(info));
            text += std::format("  Abschnitt {:8} RVA {:#x} Größe {:#x} Flags {:#x} Schutz {:#x} Status {:#x}\n", name,
                                section->VirtualAddress, section->Misc.VirtualSize, section->Characteristics,
                                info.Protect, info.State);
        }
        return text;
    }

    uintptr_t ModuleBase() { return reinterpret_cast<uintptr_t>(GetModuleHandleW(nullptr)); }

    bool HasSignature(const std::string& name)
    {
        return UserOverrides().count(name) > 0 || BuiltIn().count(name) > 0;
    }

    std::vector<void*> FindAll(const std::string& text, size_t limit)
    {
        std::vector<void*> result;
        if (const auto pattern = Parse(text))
            Scan(*pattern, limit, nullptr, &result);
        return result;
    }

    bool IsCodeAddress(const void* address, size_t length)
    {
        const auto* begin = static_cast<const uint8_t*>(address);
        for (const Range& range : CodeRanges())
            if (begin >= range.begin && begin + length <= range.end)
                return true;
        return false;
    }

    SignatureResult FindFunction(const std::string& name)
    {
        SignatureResult result;
        std::vector<std::pair<std::string, std::string>> candidates; // (Muster, Herkunft)

        if (auto it = UserOverrides().find(name); it != UserOverrides().end())
            for (const auto& p : it->second)
                candidates.emplace_back(p, "signatures.cfg");
        if (auto it = BuiltIn().find(name); it != BuiltIn().end())
            for (const auto& p : it->second)
                candidates.emplace_back(p, "eingebaut");

        if (candidates.empty())
        {
            result.detail = "keine Signatur bekannt";
            return result;
        }

        std::string tried;
        int index = 0;
        for (const auto& [pattern, source] : candidates)
        {
            ++index;
            if (!Parse(pattern))
            {
                tried += std::format(" #{} ({}): ungültiges Muster;", index, source);
                continue;
            }
            void* address = nullptr;
            const size_t matches = CountMatches(pattern, 2, &address);
            if (matches == 1)
            {
                result.address = address;
                result.detail = std::format("Muster #{} ({}) passt genau einmal", index, source);
                return result;
            }
            tried += matches == 0 ? std::format(" #{} ({}): nicht gefunden;", index, source)
                                  : std::format(" #{} ({}): mehrfach gefunden, zu unsicher;", index, source);
        }
        result.detail = "kein passendes Muster:" + tried;
        return result;
    }
}
