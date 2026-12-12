#include "game/Packets.h"

#include "core/Log.h"
#include "game/GameHooks.h"
#include "game/Signatures.h"

#include <MinHook.h>
#include <windows.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cstring>
#include <format>
#include <map>
#include <mutex>
#include <set>
#include <string_view>
#include <utility>
#include <vector>

namespace bc::game::packets
{
    namespace
    {
        // -------------------------------------------------------------------
        // Aufbau der Objekte in Minecraft 1.26.70 (aus der Minecraft.Windows.exe
        // ermittelt, deckt sich mit den öffentlichen Headern von LeviLamina).
        //
        // Packet (Bauplan = "vtable", eine Liste von Funktionen):
        //   [1] getId()            -> int
        //   [2] getName()          -> std::string_view
        //   [6] write(BinaryStream&)        eigene Funktion jeder Paketart
        //   [7] write(BinaryStream&, ctx)   bei allen Paketen dieselbe Funktion
        //   Feld bei +0x20: Zeiger auf den Dispatcher der Paketart.
        // Dispatcher: [1] handle(NetworkIdentifier&, NetEventCallback&, shared_ptr<Packet>&)
        // BinaryStream: 0x50 Bytes, siehe GameStream unten.
        // -------------------------------------------------------------------
        constexpr size_t kGetIdIndex = 1;
        constexpr size_t kGetNameIndex = 2;
        constexpr size_t kWriteIndex = 6;
        constexpr size_t kWriteWithContextIndex = 7;
        constexpr size_t kHandlerOffset = 0x20;
        constexpr size_t kHandleIndex = 1;

        // Fehlertext in ReadOnlyBinaryStream::read. Über ihn finden wir den Bauplan des BinaryStream.
        constexpr const char* kStreamErrorText =
            "BinaryStream read() overflow checkedNumber = {}, mReadPointer = {}, buffer Length is = {} bytes";

        // std::string von Microsofts C++-Bibliothek (Minecraft nutzt dieselbe).
        struct GameString
        {
            union
            {
                char buffer[16];
                char* pointer;
            };
            size_t size;
            size_t capacity; // <= 15: Text steht direkt in buffer
        };
        static_assert(sizeof(GameString) == 0x20);

        // BinaryStream von Minecraft (erbt von ReadOnlyBinaryStream).
        struct GameStream
        {
            const void* vtable;
            GameString owned;      // +0x08 eigener Puffer
            const char* viewData;  // +0x28 std::string_view auf den Puffer
            size_t viewSize;       // +0x30
            size_t readPointer;    // +0x38
            bool overflow;         // +0x40
            uint8_t padding[7];
            GameString* buffer;    // +0x48 hierhin wird geschrieben (zeigt auf owned)
        };
        static_assert(sizeof(GameStream) == 0x50);

        // Was createPacket zurückgibt: std::shared_ptr<Packet> = Objekt + Verwaltungsblock.
        struct SharedPacket
        {
            void* packet = nullptr;
            void* control = nullptr;
        };

        using CreatePacketFn = SharedPacket* (*)(SharedPacket* out, int id);
        using GetIdFn = int (*)(const void* packet);
        using GetNameFn = std::string_view* (*)(const void* packet, std::string_view* out);
        using WriteFn = void (*)(const void* packet, GameStream* stream);
        using StreamDestructorFn = void* (*)(GameStream* stream, unsigned flags);
        using StreamWriteByteFn = void (*)(GameStream* stream, uint8_t value, const char*, const char*);
        using HandleFn = void (*)(void* dispatcher, void* networkId, void* callback, void* sharedPacket);

        template <typename T>
        T VirtualFunction(const void* object, size_t index)
        {
            const auto* table = *static_cast<void* const* const*>(object);
            return reinterpret_cast<T>(table[index]);
        }

        // ---------------------------------------------------------------
        // Aufrufe in Minecraft mit Absturzschutz (SEH): Stimmt unsere Annahme
        // über den Aufbau nicht, gibt es eine Fehlermeldung statt eines Absturzes.
        // In diesen Funktionen dürfen keine C++-Objekte mit Destruktor stehen.
        // ---------------------------------------------------------------
#ifdef _MSC_VER
#define BC_TRY __try
#define BC_EXCEPT __except (EXCEPTION_EXECUTE_HANDLER)
#else
#define BC_TRY if (true)
#define BC_EXCEPT else
#endif

        bool SafeCreate(CreatePacketFn create, int id, SharedPacket* out)
        {
            BC_TRY
            {
                create(out, id);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeGetId(const void* packet, int* id)
        {
            BC_TRY
            {
                *id = VirtualFunction<GetIdFn>(packet, kGetIdIndex)(packet);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeGetName(const void* packet, std::string_view* name)
        {
            BC_TRY
            {
                VirtualFunction<GetNameFn>(packet, kGetNameIndex)(packet, name);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeWrite(const void* packet, GameStream* stream)
        {
            BC_TRY
            {
                VirtualFunction<WriteFn>(packet, kWriteIndex)(packet, stream);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeWriteByte(GameStream* stream, uint8_t value)
        {
            BC_TRY
            {
                VirtualFunction<StreamWriteByteFn>(stream, 3)(stream, value, nullptr, nullptr);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeDestroy(GameStream* stream)
        {
            BC_TRY
            {
                // Flag 0 = nur aufräumen (Puffer freigeben), das Objekt selbst liegt bei uns.
                VirtualFunction<StreamDestructorFn>(stream, 0)(stream, 0);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        bool SafeReadPointer(const void* address, const void** out)
        {
            BC_TRY
            {
                *out = *static_cast<const void* const*>(address);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        // Wie viele Bytes stehen im Puffer des Streams? (Puffer = std::string, auf den +0x48 zeigt.)
        bool SafeStreamSize(const GameStream* stream, size_t* size)
        {
            BC_TRY
            {
                const GameString* buffer = stream->buffer;
                if (!buffer)
                    return false;
                *size = buffer->size;
                return true;
            }
            BC_EXCEPT { return false; }
        }

        // Bytes [from, from + count) aus dem Puffer des Streams kopieren.
        bool SafeStreamCopy(const GameStream* stream, size_t from, size_t count, char* out)
        {
            BC_TRY
            {
                const GameString* buffer = stream->buffer;
                if (!buffer || from + count > buffer->size)
                    return false;
                const char* data = buffer->capacity > 15 ? buffer->pointer : buffer->buffer;
                std::memcpy(out, data + from, count);
                return true;
            }
            BC_EXCEPT { return false; }
        }

        // ---------------------------------------------------------------
        // Zustand
        // ---------------------------------------------------------------
        constexpr size_t kMaxHooks = 512;

        struct Hook
        {
            void* target = nullptr;
            std::atomic<HandleFn> original{nullptr};
            int id = -1; // -1 = mehrere Paketarten teilen sich diese Funktion -> Nummer zur Laufzeit lesen
        };

        std::mutex g_installMutex;
        bool g_installed = false;
        std::string g_installError;
        std::string g_description;

        std::array<Hook, kMaxHooks> g_hooks;
        size_t g_hookCount = 0;
        std::atomic<Observer> g_observer{nullptr};

        // Sende-Hooks: die write-Funktionen der Paketarten aus kObservedSentIds, plus die gemeinsame
        // write(stream, ctx), falls das Spiel beim Senden nur diese aufruft.
        constexpr size_t kMaxWriteHooks = std::size(kObservedSentIds);
        using WriteWithContextFn = void (*)(const void* packet, GameStream* stream, void* context, void* extra);

        struct WriteHook
        {
            std::atomic<WriteFn> original{nullptr};
            int id = -1; // -1 = mehrere Paketarten teilen sich diese Funktion -> Nummer zur Laufzeit lesen
        };

        std::array<WriteHook, kMaxWriteHooks> g_writeHooks;
        size_t g_writeHookCount = 0;
        // write(stream, ctx): die gemeinsame plus eigene der beobachteten Paketarten (falls abweichend).
        constexpr size_t kMaxContextHooks = kMaxWriteHooks + 1;
        struct ContextHook
        {
            std::atomic<WriteWithContextFn> original{nullptr};
        };
        std::array<ContextHook, kMaxContextHooks> g_contextHooks;
        size_t g_contextHookCount = 0;

        // Zähler für die Diagnose: Laufen die Sende-Hooks überhaupt, und klappt das Ablesen?
        std::atomic<uint64_t> g_writeCalls{0};        // write(stream) aufgerufen (ohne unser eigenes Umwandeln)
        std::atomic<uint64_t> g_contextCalls{0};      // write(stream, ctx) aufgerufen
        std::atomic<uint64_t> g_observedCalls{0};     // davon eine beobachtete Paketart
        std::atomic<uint64_t> g_readFailures{0};      // Puffer ließ sich nicht ablesen
        std::atomic<SentObserver> g_sentObserver{nullptr};

        // Baupläne (vtables) aller Paketarten, sortiert. Damit prüfen wir in den Sende-Hooks, dass wirklich ein
        // Paket umgewandelt wird, bevor wir es nach seiner Nummer fragen.
        std::vector<const void*> g_packetVtables;

        // Ist gesetzt, solange WIR ein Paket umwandeln (Serialize). Das ist kein Senden des Spiels.
        thread_local bool t_ownSerialize = false;
        // Hat write(stream) das Paket schon mitgelesen? Dann lässt write(stream, ctx) es aus.
        thread_local bool t_capturedInWrite = false;

        const void* g_streamVtable = nullptr;
        std::vector<std::string> g_names(kMaxPacketId);
        std::vector<SharedPacket> g_keepAlive; // Beispielpakete bleiben bestehen (winziges, einmaliges Leck)

        template <size_t I>
        void HandleDetour(void* dispatcher, void* networkId, void* callback, void* sharedPacket)
        {
            Hook& hook = g_hooks[I];
            if (const Observer observer = g_observer.load(std::memory_order_acquire))
            {
                Received received;
                received.packet = sharedPacket ? *static_cast<void* const*>(sharedPacket) : nullptr;
                received.receiverType = callback ? *static_cast<void* const*>(callback) : nullptr;
                received.id = hook.id;
                if (received.packet && (received.id >= 0 || SafeGetId(received.packet, &received.id)))
                    observer(received);
            }
            hook.original.load(std::memory_order_relaxed)(dispatcher, networkId, callback, sharedPacket);
        }

        template <size_t... I>
        constexpr std::array<void*, sizeof...(I)> MakeDetours(std::index_sequence<I...>)
        {
            return {reinterpret_cast<void*>(&HandleDetour<I>)...};
        }

        const std::array<void*, kMaxHooks>& Detours()
        {
            static const auto detours = MakeDetours(std::make_index_sequence<kMaxHooks>{});
            return detours;
        }

        bool IsObservedSentId(int id)
        {
            return std::find(std::begin(kObservedSentIds), std::end(kObservedSentIds), id) != std::end(kObservedSentIds);
        }

        // Paketnummer eines Objekts, aber nur, wenn es sicher ein Paket ist. -1 sonst.
        int CheckedPacketId(const void* packet)
        {
            if (!packet)
                return -1;
            const void* vtable = nullptr;
            if (!SafeReadPointer(packet, &vtable))
                return -1;
            if (!std::binary_search(g_packetVtables.begin(), g_packetVtables.end(), vtable))
                return -1;
            int id = -1;
            return SafeGetId(packet, &id) ? id : -1;
        }

        // Liest ab, was seit "before" neu im Puffer steht, und meldet es dem Beobachter.
        bool ReportWritten(SentObserver observer, int id, const GameStream* stream, size_t before, bool withContext)
        {
            size_t after = 0;
            if (!SafeStreamSize(stream, &after) || after <= before || after - before > (16u << 20))
            {
                g_readFailures.fetch_add(1, std::memory_order_relaxed);
                return false;
            }
            thread_local std::string copy;
            copy.resize(after - before);
            if (!SafeStreamCopy(stream, before, copy.size(), copy.data()))
                return false;
            Sent sent;
            sent.id = id;
            sent.data = copy.data();
            sent.size = copy.size();
            sent.mayHaveHeader = withContext;
            observer(sent);
            return true;
        }

        template <size_t I>
        void WriteDetour(const void* packet, GameStream* stream)
        {
            WriteHook& hook = g_writeHooks[I];
            const WriteFn original = hook.original.load(std::memory_order_relaxed);
            const SentObserver observer = g_sentObserver.load(std::memory_order_acquire);
            size_t before = 0;
            if (!observer || t_ownSerialize || !stream || !SafeStreamSize(stream, &before))
            {
                original(packet, stream);
                return;
            }
            const int id = hook.id >= 0 ? hook.id : CheckedPacketId(packet);
            g_writeCalls.fetch_add(1, std::memory_order_relaxed);
            if (IsObservedSentId(id))
                g_observedCalls.fetch_add(1, std::memory_order_relaxed);

            original(packet, stream);

            // Was jetzt neu im Puffer steht, ist genau dieses Paket (ohne Kopf).
            if (IsObservedSentId(id) && ReportWritten(observer, id, stream, before, false))
                t_capturedInWrite = true;
        }

        template <size_t... I>
        constexpr std::array<void*, sizeof...(I)> MakeWriteDetours(std::index_sequence<I...>)
        {
            return {reinterpret_cast<void*>(&WriteDetour<I>)...};
        }

        const std::array<void*, kMaxWriteHooks>& WriteDetours()
        {
            static const auto detours = MakeWriteDetours(std::make_index_sequence<kMaxWriteHooks>{});
            return detours;
        }

        // write(stream, ctx). Ruft sie intern write(stream) auf, hat das schon WriteDetour erledigt.
        // Sonst lesen wir hier ab (dann evtl. mit Paket-Kopf davor).
        template <size_t I>
        void WriteWithContextDetour(const void* packet, GameStream* stream, void* context, void* extra)
        {
            const WriteWithContextFn original = g_contextHooks[I].original.load(std::memory_order_relaxed);
            const SentObserver observer = g_sentObserver.load(std::memory_order_acquire);
            size_t before = 0;
            if (!observer || t_ownSerialize || !stream || !SafeStreamSize(stream, &before))
            {
                original(packet, stream, context, extra);
                return;
            }
            const int id = CheckedPacketId(packet);
            g_contextCalls.fetch_add(1, std::memory_order_relaxed);
            const bool previous = t_capturedInWrite;
            t_capturedInWrite = false;

            original(packet, stream, context, extra);

            if (!t_capturedInWrite && IsObservedSentId(id))
            {
                g_observedCalls.fetch_add(1, std::memory_order_relaxed);
                ReportWritten(observer, id, stream, before, true);
            }
            t_capturedInWrite = previous;
        }

        template <size_t... I>
        constexpr std::array<void*, sizeof...(I)> MakeContextDetours(std::index_sequence<I...>)
        {
            return {reinterpret_cast<void*>(&WriteWithContextDetour<I>)...};
        }

        const std::array<void*, kMaxContextHooks>& ContextDetours()
        {
            static const auto detours = MakeContextDetours(std::make_index_sequence<kMaxContextHooks>{});
            return detours;
        }

        // Anfang der Funktion, in der "address" liegt (aus den Ausnahme-Tabellen der .exe).
        const uint8_t* FunctionStart(const void* address)
        {
            DWORD64 imageBase = 0;
            const RUNTIME_FUNCTION* entry =
                RtlLookupFunctionEntry(reinterpret_cast<DWORD64>(address), &imageBase, nullptr);
            // Große Funktionen sind manchmal in Teile zerlegt ("chained"). Dann zum Hauptteil gehen.
            for (int guard = 0; entry && guard < 8; ++guard)
            {
                const auto* unwind = reinterpret_cast<const uint8_t*>(imageBase + entry->UnwindData);
                const uint8_t flags = unwind[0] >> 3;
                if (!(flags & UNW_FLAG_CHAININFO))
                    break;
                const uint8_t codeCount = unwind[2];
                entry = reinterpret_cast<const RUNTIME_FUNCTION*>(unwind + 4 + ((codeCount + 1) & ~1) * 2);
            }
            return entry ? reinterpret_cast<const uint8_t*>(imageBase + entry->BeginAddress) : nullptr;
        }

        size_t CountCodePointers(void* const* table, size_t limit)
        {
            size_t count = 0;
            while (count < limit && IsCodeAddress(table[count], 1))
                ++count;
            return count;
        }

        // Bauplan des BinaryStream finden:
        // Fehlertext -> Code, der ihn benutzt (ReadOnlyBinaryStream::read) -> Baupläne, in denen
        // diese Funktion steht. Der mit ca. 30 Einträgen ist BinaryStream, der mit 2 ReadOnlyBinaryStream.
        const void* FindStreamVtable(std::string& detail)
        {
            const auto texts = FindString(kStreamErrorText, 2);
            if (texts.size() != 1)
            {
                detail = std::format("Fehlertext {}x gefunden (erwartet 1)", texts.size());
                return nullptr;
            }
            const auto references = FindRipReferences(texts[0], 4);
            if (references.empty())
            {
                detail = "Fehlertext wird von keinem Code benutzt";
                return nullptr;
            }

            std::vector<const void*> candidates;
            for (const void* reference : references)
            {
                const uint8_t* function = FunctionStart(reference);
                if (!function)
                    continue;
                for (const void* slot : FindPointers(function, 8))
                {
                    auto* const* table = static_cast<void* const*>(slot) - 1;
                    if (!IsCodeAddress(table[0], 1))
                        continue;
                    const size_t length = CountCodePointers(table, 64);
                    if (length >= 20 && length <= 48)
                        candidates.push_back(table);
                }
            }
            if (candidates.size() != 1)
            {
                detail = std::format("{} Kandidaten für BinaryStream (erwartet 1)", candidates.size());
                return nullptr;
            }
            detail = std::format("BinaryStream-Bauplan bei +{:#x}",
                                 reinterpret_cast<uintptr_t>(candidates[0]) - ModuleBase());
            return candidates[0];
        }

        void InitStream(GameStream& stream)
        {
            std::memset(&stream, 0, sizeof(stream));
            stream.vtable = g_streamVtable;
            stream.owned.capacity = 15;
            stream.viewData = stream.owned.buffer;
            stream.buffer = &stream.owned;
        }

        const char* StreamData(const GameStream& stream)
        {
            return stream.owned.capacity > 15 ? stream.owned.pointer : stream.owned.buffer;
        }

        // Kurzer Test: ein Byte schreiben und prüfen, dass genau dieses Byte im Puffer steht.
        bool StreamSelfTest()
        {
            GameStream stream;
            InitStream(stream);
            if (!SafeWriteByte(&stream, 0x5A))
                return false;
            const bool ok = stream.owned.size == 1 && StreamData(stream)[0] == 0x5A && stream.buffer == &stream.owned;
            SafeDestroy(&stream);
            return ok;
        }

        bool InstallLocked(std::string& error)
        {
            if (!HooksAllowed())
            {
                error = SkipReason().empty() ? "Spiel-Hooks sind aus." : SkipReason();
                return false;
            }

            // 1) createPacket per Signatur.
            const SignatureResult create = FindFunction("MinecraftPackets::createPacket");
            if (!create.address)
            {
                error = "MinecraftPackets::createPacket nicht gefunden: " + create.detail;
                return false;
            }
            const auto createPacket = reinterpret_cast<CreatePacketFn>(create.address);

            // 2) BinaryStream.
            std::string streamDetail;
            g_streamVtable = FindStreamVtable(streamDetail);
            if (!g_streamVtable)
            {
                error = "BinaryStream nicht gefunden: " + streamDetail;
                return false;
            }
            if (!StreamSelfTest())
            {
                error = "BinaryStream-Selbsttest fehlgeschlagen (Aufbau passt nicht zu dieser Version)";
                return false;
            }

            // 3) Alle Paketarten erzeugen und prüfen.
            struct Found
            {
                int id;
                void* handle;
                const void* writeWithContext;
                void* write;
            };
            std::vector<Found> found;
            size_t wrongId = 0;
            for (int id = 1; id < kMaxPacketId; ++id)
            {
                SharedPacket shared;
                if (!SafeCreate(createPacket, id, &shared))
                {
                    error = std::format("createPacket({}) ist abgestürzt (abgefangen)", id);
                    return false;
                }
                if (!shared.packet)
                    continue;
                g_keepAlive.push_back(shared);

                int actualId = -1;
                std::string_view name;
                if (!SafeGetId(shared.packet, &actualId) || actualId != id || !SafeGetName(shared.packet, &name) ||
                    name.size() > 128 || !name.ends_with("Packet"))
                {
                    ++wrongId;
                    continue;
                }
                g_names[id] = std::string(name);

                const auto* bytes = static_cast<const uint8_t*>(shared.packet);
                void* handler = *reinterpret_cast<void* const*>(bytes + kHandlerOffset);
                if (!handler)
                    continue;
                void* handle = VirtualFunction<void*>(handler, kHandleIndex);
                const void* withContext = VirtualFunction<const void*>(shared.packet, kWriteWithContextIndex);
                if (!IsCodeAddress(handle, 8) || !IsCodeAddress(VirtualFunction<void*>(shared.packet, kWriteIndex), 8))
                {
                    ++wrongId;
                    continue;
                }
                found.push_back({id, handle, withContext, VirtualFunction<void*>(shared.packet, kWriteIndex)});
            }

            if (found.size() < 100 || wrongId > found.size() / 10)
            {
                error = std::format("Paket-Aufbau passt nicht ({} gültige, {} unpassende Paketarten)", found.size(),
                                    wrongId);
                return false;
            }

            // Plausibilität des Bauplans: write(stream, ctx) ist bei (fast) allen Paketen dieselbe Funktion.
            std::map<const void*, size_t> withContextCount;
            for (const Found& f : found)
                ++withContextCount[f.writeWithContext];
            size_t most = 0;
            for (const auto& [address, count] : withContextCount)
                most = std::max(most, count);
            if (most * 10 < found.size() * 9)
            {
                error = "Paket-Bauplan hat sich verändert (write-Funktionen passen nicht ins Muster)";
                return false;
            }

            // 4) Dispatcher-Funktionen einhängen (jede nur einmal).
            std::map<void*, int> uniqueHandles; // Funktion -> Paketnummer (-1 bei mehreren)
            for (const Found& f : found)
            {
                auto [it, inserted] = uniqueHandles.emplace(f.handle, f.id);
                if (!inserted)
                    it->second = -1;
            }
            if (uniqueHandles.size() > kMaxHooks)
            {
                error = std::format("Zu viele Dispatcher ({})", uniqueHandles.size());
                return false;
            }

            ArmCrashGuard();
            size_t queued = 0;
            for (const auto& [handle, id] : uniqueHandles)
            {
                Hook& hook = g_hooks[g_hookCount];
                HandleFn original = nullptr;
                if (MH_CreateHook(handle, Detours()[g_hookCount], reinterpret_cast<void**>(&original)) != MH_OK)
                    continue;
                hook.target = handle;
                hook.id = id;
                hook.original = original;
                ++g_hookCount;
                if (MH_QueueEnableHook(handle) == MH_OK)
                    ++queued;
            }
            // Sende-Hooks. Teilen sich mehrere Paketarten eine write-Funktion (neuere Pakete nutzen eine
            // gemeinsame), fragt der Hook zur Laufzeit nach der Nummer; vorher prüft er am Bauplan, dass es
            // wirklich ein Paket ist (g_packetVtables).
            for (const SharedPacket& shared : g_keepAlive)
                g_packetVtables.push_back(*static_cast<const void* const*>(shared.packet));
            std::sort(g_packetVtables.begin(), g_packetVtables.end());
            g_packetVtables.erase(std::unique(g_packetVtables.begin(), g_packetVtables.end()), g_packetVtables.end());

            std::map<void*, int> writeUsers;
            for (const Found& f : found)
                ++writeUsers[f.write];
            std::map<void*, int> writeTargets; // Funktion -> Paketnummer (-1 bei mehreren)
            for (const int wanted : kObservedSentIds)
            {
                const auto it = std::find_if(found.begin(), found.end(), [&](const Found& f) { return f.id == wanted; });
                if (it != found.end() && !uniqueHandles.contains(it->write))
                    writeTargets.emplace(it->write, writeUsers[it->write] == 1 ? wanted : -1);
            }
            size_t writeQueued = 0, writeShared = 0;
            for (const auto& [target, id] : writeTargets)
            {
                if (g_writeHookCount >= kMaxWriteHooks)
                    break;
                WriteHook& hook = g_writeHooks[g_writeHookCount];
                WriteFn original = nullptr;
                if (MH_CreateHook(target, WriteDetours()[g_writeHookCount], reinterpret_cast<void**>(&original)) != MH_OK)
                    continue;
                hook.id = id;
                hook.original = original;
                ++g_writeHookCount;
                if (MH_QueueEnableHook(target) == MH_OK)
                {
                    ++writeQueued;
                    writeShared += id < 0 ? 1 : 0;
                }
            }

            // write(stream, ctx): die gemeinsame (die mit den meisten Nutzern, siehe Plausibilitätsprüfung oben)
            // und die eigenen der beobachteten Paketarten. Neuere Pakete überschreiben diese Funktion und
            // rufen write(stream) dann gar nicht auf; dann hilft nur ein Hook hier.
            std::set<void*> contextTargets;
            for (const auto& [address, count] : withContextCount)
                if (count == most)
                    contextTargets.insert(const_cast<void*>(address));
            for (const int wanted : kObservedSentIds)
            {
                const auto it = std::find_if(found.begin(), found.end(), [&](const Found& f) { return f.id == wanted; });
                if (it != found.end())
                    contextTargets.insert(const_cast<void*>(it->writeWithContext));
            }
            size_t contextQueued = 0;
            for (void* target : contextTargets)
            {
                if (g_contextHookCount >= kMaxContextHooks || uniqueHandles.contains(target) || writeTargets.contains(target))
                    continue;
                WriteWithContextFn original = nullptr;
                if (MH_CreateHook(target, ContextDetours()[g_contextHookCount], reinterpret_cast<void**>(&original)) != MH_OK)
                    continue;
                g_contextHooks[g_contextHookCount].original = original;
                ++g_contextHookCount;
                if (MH_QueueEnableHook(target) == MH_OK)
                    ++contextQueued;
            }

            // Alle auf einmal aktivieren: Minecraft wird dafür nur einmal kurz angehalten.
            if (queued == 0 || MH_ApplyQueued() != MH_OK)
            {
                error = "Paket-Hooks konnten nicht aktiviert werden";
                return false;
            }

            g_description = std::format("createPacket: {}\n{}\nPaketarten: {} gültig, {} unpassend\n"
                                        "Dispatcher-Hooks: {} von {} aktiv\n"
                                        "Sende-Hooks: {} write-Funktionen ({} davon geteilt), {} write(ctx)-Funktionen\n",
                                        create.detail, streamDetail, found.size(), wrongId, queued,
                                        uniqueHandles.size(), writeQueued, writeShared,
                                        contextQueued);
            log::Info("Paket-Hooks: {} Paketarten, {} Dispatcher und {} Sende-Funktionen eingehängt. {}", found.size(),
                      queued, writeQueued, streamDetail);
            return true;
        }
    }

    bool Install(std::string& error)
    {
        std::scoped_lock lock(g_installMutex);
        if (g_installed)
            return true;
        if (!g_installError.empty())
        {
            error = g_installError; // nicht mehrfach versuchen: Ergebnis ändert sich in dieser Sitzung nicht
            return false;
        }
        if (InstallLocked(error))
        {
            g_installed = true;
            Report("Packet hooks", "Replay", HookState::Active, g_description);
            return true;
        }
        g_installError = error;
        log::Info("Paket-Hooks: nicht möglich. {}", error);
        Report("Packet hooks", "Replay", HookState::NotFound, error);
        return false;
    }

    bool IsInstalled()
    {
        std::scoped_lock lock(g_installMutex);
        return g_installed;
    }

    void SetObserver(Observer observer) { g_observer.store(observer, std::memory_order_release); }

    void SetSentObserver(SentObserver observer) { g_sentObserver.store(observer, std::memory_order_release); }

    const std::string& Name(int id)
    {
        static const std::string empty;
        return id > 0 && id < kMaxPacketId ? g_names[id] : empty;
    }

    bool Serialize(const void* packet, std::string& out)
    {
        out.clear();
        if (!g_streamVtable || !packet)
            return false;
        GameStream stream;
        InitStream(stream);
        t_ownSerialize = true; // unser eigenes Umwandeln ist kein Senden (siehe WriteDetour)
        const bool written = SafeWrite(packet, &stream);
        t_ownSerialize = false;
        if (written && stream.buffer == &stream.owned)
            out.assign(StreamData(stream), stream.owned.size);
        SafeDestroy(&stream);
        return written;
    }

    std::string SendStatistics()
    {
        return std::format("Sende-Hooks liefen: write {} Mal, write(ctx) {} Mal, beobachtete Paketarten {} Mal, "
                           "Puffer nicht lesbar {} Mal\n",
                           g_writeCalls.load(), g_contextCalls.load(), g_observedCalls.load(), g_readFailures.load());
    }

    std::string Describe()
    {
        std::scoped_lock lock(g_installMutex);
        if (g_installed)
            return g_description;
        return g_installError.empty() ? "noch nicht eingerichtet\n" : "Fehler: " + g_installError + "\n";
    }
}
