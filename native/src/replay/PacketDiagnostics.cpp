#include "replay/PacketDiagnostics.h"

#include "core/Log.h"
#include "core/Paths.h"
#include "game/GameHooks.h"
#include "game/GameVersion.h"
#include "game/Packets.h"

#include <windows.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cstring>
#include <filesystem>
#include <format>
#include <fstream>
#include <mutex>
#include <thread>
#include <vector>

namespace bc::replay::diagnostics
{
    namespace
    {
        using Clock = std::chrono::steady_clock;
        using game::packets::kMaxPacketId;

        // Wichtige Paketnummern (Minecraft 1.26.70).
        constexpr int kStartGame = 11;
        constexpr int kAddPlayer = 12;
        constexpr int kAddActor = 13;
        constexpr int kMovePlayer = 19;
        constexpr int kUpdateBlock = 21;
        constexpr int kLevelChunk = 58;
        constexpr int kPlayerList = 63;
        constexpr int kMoveActorDelta = 111;
        constexpr int kClientCacheMissResponse = 136;
        constexpr int kSubChunk = 174;
        constexpr int kLogin = 1;

        // Empfänger-Nummer in packets-raw.bin für Pakete, die das Spiel an einen fremden Server SENDET.
        // (Gegenstück: RawCapture.SentByGameReceiver im Kairo Client.)
        constexpr uint8_t kSentByGame = 0x80;
        // Dasselbe, aber über write(stream, ctx) gelesen: Vielleicht steht der Paket-Kopf noch davor.
        constexpr uint8_t kSentByGameMaybeHeader = 0x81;
        std::atomic<uint64_t> g_sentWithContext{0};

        // Rohdaten nur für die ersten Minuten, damit die Datei nicht riesig wird.
        constexpr uint64_t kRawByteLimit = 300ull * 1024 * 1024;
        constexpr auto kRawTimeLimit = std::chrono::minutes(15);

        // Bis zu vier verschiedene Empfänger (Spiel, eingebauter Server, ...).
        constexpr int kMaxReceivers = 4;

        struct Receiver
        {
            std::atomic<const void*> type{nullptr};
            std::array<std::atomic<uint32_t>, kMaxPacketId> counts{};
            std::array<std::atomic<uint64_t>, kMaxPacketId> bytes{};
            std::array<std::atomic<uint32_t>, kMaxPacketId> failures{};
        };

        std::array<Receiver, kMaxReceivers> g_receivers;
        Receiver g_sent; // vom Spiel gesendet (nur bei fremden Servern)
        std::atomic<Status> g_status{Status::Idle};
        std::mutex g_messageMutex;
        std::string g_message;

        std::atomic<long long> g_startTicks{0};
        std::atomic<long long> g_stopTicks{0};
        std::atomic<uint64_t> g_packets{0};
        std::atomic<uint64_t> g_bytes{0};
        std::atomic<uint64_t> g_failures{0};
        std::atomic<uint64_t> g_rawBytes{0};
        std::atomic<bool> g_rawCapturing{false};

        std::mutex g_pendingMutex;
        std::vector<char> g_pending; // fertige Datensätze für packets-raw.bin

        std::thread g_writer;
        std::atomic<bool> g_writerRunning{false};

        std::filesystem::path Folder() { return paths::DataDirectory() / L"replay-test"; }

        void SetMessage(std::string text)
        {
            std::scoped_lock lock(g_messageMutex);
            g_message = std::move(text);
        }

        double Seconds()
        {
            const long long start = g_startTicks.load();
            if (start == 0)
                return 0.0;
            const long long stop = g_stopTicks.load();
            const long long end = stop != 0 ? stop : Clock::now().time_since_epoch().count();
            return std::chrono::duration<double>(Clock::duration(end - start)).count();
        }

        int ReceiverIndex(const void* type)
        {
            for (int i = 0; i < kMaxReceivers; ++i)
            {
                const void* current = g_receivers[i].type.load(std::memory_order_acquire);
                if (current == type)
                    return i;
                if (current == nullptr)
                {
                    const void* expected = nullptr;
                    if (g_receivers[i].type.compare_exchange_strong(expected, type) || expected == type)
                        return i;
                }
            }
            return -1;
        }

        template <typename T>
        void Append(std::vector<char>& out, T value)
        {
            const auto* bytes = reinterpret_cast<const char*>(&value);
            out.insert(out.end(), bytes, bytes + sizeof(T));
        }

        void AppendRaw(uint8_t receiver, int id, const char* data, size_t size);

        // Läuft im Thread von Minecraft, der das Paket gerade verarbeitet.
        void Observe(const game::packets::Received& received)
        {
            if (g_status.load(std::memory_order_relaxed) != Status::Running)
                return;
            if (received.id <= 0 || received.id >= kMaxPacketId)
                return;
            const int index = ReceiverIndex(received.receiverType);
            if (index < 0)
                return;

            thread_local std::string buffer;
            const bool ok = game::packets::Serialize(received.packet, buffer);

            Receiver& receiver = g_receivers[index];
            receiver.counts[received.id].fetch_add(1, std::memory_order_relaxed);
            g_packets.fetch_add(1, std::memory_order_relaxed);
            if (!ok)
            {
                receiver.failures[received.id].fetch_add(1, std::memory_order_relaxed);
                g_failures.fetch_add(1, std::memory_order_relaxed);
                return;
            }
            receiver.bytes[received.id].fetch_add(buffer.size(), std::memory_order_relaxed);
            g_bytes.fetch_add(buffer.size(), std::memory_order_relaxed);
            game::ReportHealthy();

            // Login enthält die Zugangsdaten des Kontos (Xbox-Anmeldung). Für ein Replay braucht man davon nur
            // die Protokollnummer am Anfang (4 Bytes); der Rest kommt gar nicht erst in die Datei.
            const size_t keep = received.id == kLogin ? std::min<size_t>(buffer.size(), 4) : buffer.size();
            AppendRaw(static_cast<uint8_t>(index), received.id, buffer.data(), keep);
        }

        // Läuft im Thread von Minecraft, der das Paket gerade sendet (nur bei fremden Servern).
        void ObserveSent(const game::packets::Sent& sent)
        {
            if (g_status.load(std::memory_order_relaxed) != Status::Running)
                return;
            if (sent.id <= 0 || sent.id >= kMaxPacketId || sent.id == kLogin)
                return;
            g_sent.counts[sent.id].fetch_add(1, std::memory_order_relaxed);
            g_sent.bytes[sent.id].fetch_add(sent.size, std::memory_order_relaxed);
            if (sent.mayHaveHeader)
                g_sentWithContext.fetch_add(1, std::memory_order_relaxed);
            AppendRaw(sent.mayHaveHeader ? kSentByGameMaybeHeader : kSentByGame, sent.id, sent.data, sent.size);
        }

        // Datensatz für packets-raw.bin anhängen (wird im Hintergrund geschrieben).
        void AppendRaw(uint8_t receiver, int id, const char* data, size_t size)
        {
            if (!g_rawCapturing.load(std::memory_order_relaxed))
                return;

            const auto elapsed = Clock::now().time_since_epoch().count() - g_startTicks.load();
            const auto milliseconds = static_cast<uint32_t>(
                std::chrono::duration_cast<std::chrono::milliseconds>(Clock::duration(elapsed)).count());
            if (std::chrono::milliseconds(milliseconds) > kRawTimeLimit ||
                g_rawBytes.load(std::memory_order_relaxed) + size > kRawByteLimit)
            {
                g_rawCapturing = false;
                return;
            }

            // Datensatz: Zeit (ms) | Empfänger | Paketnummer | Länge | Bytes
            std::scoped_lock lock(g_pendingMutex);
            Append<uint32_t>(g_pending, milliseconds);
            Append<uint8_t>(g_pending, receiver);
            Append<uint16_t>(g_pending, static_cast<uint16_t>(id));
            Append<uint32_t>(g_pending, static_cast<uint32_t>(size));
            g_pending.insert(g_pending.end(), data, data + size);
            g_rawBytes.fetch_add(size + 11, std::memory_order_relaxed);
        }

        std::string Megabytes(uint64_t bytes) { return std::format("{:.2f} MB", bytes / (1024.0 * 1024.0)); }

        void WriteReport()
        {
            const double seconds = std::max(Seconds(), 0.001);
            std::string text;
            text += "Kairo Client – Replay-Test 1 (Paket-Diagnose)\n";
            text += "==============================================\n";
            text += std::format("Minecraft-Version: {}\n", game::MinecraftVersion());
            text += std::format("Laufzeit: {:.0f} Sekunden\n", seconds);
            text += std::format("Pakete gesamt: {}, umgewandelt: {} ({} pro Minute), nicht umwandelbar: {}\n",
                                g_packets.load(), Megabytes(g_bytes.load()),
                                Megabytes(static_cast<uint64_t>(g_bytes.load() * 60.0 / seconds)), g_failures.load());
            text += std::format("Rohdaten gespeichert: {}{}\n\n", Megabytes(g_rawBytes.load()),
                                g_rawCapturing ? " (läuft)" : " (beendet, Grenze 15 Minuten bzw. 300 MB)");
            text += "Einrichtung:\n" + game::packets::Describe() + "\n";

            for (int r = 0; r < kMaxReceivers; ++r)
            {
                Receiver& receiver = g_receivers[r];
                const void* type = receiver.type.load();
                if (!type)
                    continue;
                const bool isGame = receiver.counts[kStartGame].load() > 0;
                uint64_t count = 0, bytes = 0;
                for (int id = 0; id < kMaxPacketId; ++id)
                {
                    count += receiver.counts[id].load();
                    bytes += receiver.bytes[id].load();
                }
                text += std::format("Empfänger {} (Bauplan +{:#x}): {}\n", r,
                                    reinterpret_cast<uintptr_t>(type) - reinterpret_cast<uintptr_t>(GetModuleHandleW(nullptr)),
                                    isGame ? "SPIEL (hat StartGame bekommen)"
                                           : "anderer Empfänger (vermutlich der eingebaute Server einer eigenen Welt)");
                text += std::format("  {} Pakete, {}\n", count, Megabytes(bytes));
                if (isGame)
                {
                    auto line = [&](const char* label, int id)
                    { text += std::format("  {:<34} {}\n", label, receiver.counts[id].load()); };
                    line("Chunks (LevelChunk):", kLevelChunk);
                    line("Chunk-Teile (SubChunk):", kSubChunk);
                    line("Chunk-Zwischenspeicher (CacheMiss):", kClientCacheMissResponse);
                    line("Spieler hinzugefügt (AddPlayer):", kAddPlayer);
                    line("Mobs hinzugefügt (AddActor):", kAddActor);
                    line("Bewegungen (MoveActorDelta):", kMoveActorDelta);
                    line("Spieler-Bewegung (MovePlayer):", kMovePlayer);
                    line("Block geändert (UpdateBlock):", kUpdateBlock);
                    line("Spielerliste (PlayerList):", kPlayerList);
                }

                struct Row
                {
                    int id;
                    uint32_t count;
                    uint64_t bytes;
                    uint32_t failures;
                };
                std::vector<Row> rows;
                for (int id = 0; id < kMaxPacketId; ++id)
                    if (const uint32_t c = receiver.counts[id].load())
                        rows.push_back({id, c, receiver.bytes[id].load(), receiver.failures[id].load()});
                std::sort(rows.begin(), rows.end(), [](const Row& a, const Row& b) { return a.bytes > b.bytes; });
                text += std::format("  {:>4}  {:<44} {:>9} {:>12} {:>7}\n", "Nr", "Paket", "Anzahl", "Bytes", "Fehler");
                for (const Row& row : rows)
                    text += std::format("  {:>4}  {:<44} {:>9} {:>12} {:>7}\n", row.id, game::packets::Name(row.id),
                                        row.count, row.bytes, row.failures);
                text += "\n";
            }

            {
                uint64_t count = 0, bytes = 0;
                for (int id = 0; id < kMaxPacketId; ++id)
                {
                    count += g_sent.counts[id].load();
                    bytes += g_sent.bytes[id].load();
                }
                text += std::format("Vom Spiel gesendet (nur auf fremden Servern): {} Pakete, {} (davon über write(ctx): {})\n",
                                    count, Megabytes(bytes), g_sentWithContext.load());
                text += game::packets::SendStatistics();
                for (const int id : game::packets::kObservedSentIds)
                    text += std::format("  {:>4}  {:<44} {:>9}\n", id, game::packets::Name(id), g_sent.counts[id].load());
                text += "\n";
            }

            std::error_code ignored;
            std::filesystem::create_directories(Folder(), ignored);
            std::ofstream(Folder() / L"packets.txt", std::ios::trunc | std::ios::binary) << text;
        }

        // Schreibt die Rohdaten im Hintergrund und alle 5 Sekunden den Bericht.
        void WriterLoop()
        {
            std::ofstream raw(Folder() / L"packets-raw.bin", std::ios::trunc | std::ios::binary);
            raw.write("KRPT", 4);
            const uint32_t version = 1;
            raw.write(reinterpret_cast<const char*>(&version), sizeof(version));

            auto lastReport = Clock::now();
            std::vector<char> chunk;
            while (true)
            {
                const bool running = g_writerRunning.load();
                {
                    std::scoped_lock lock(g_pendingMutex);
                    chunk.swap(g_pending);
                }
                if (!chunk.empty())
                {
                    raw.write(chunk.data(), static_cast<std::streamsize>(chunk.size()));
                    raw.flush();
                    chunk.clear();
                }
                if (!running)
                    break;
                if (Clock::now() - lastReport > std::chrono::seconds(5))
                {
                    WriteReport();
                    lastReport = Clock::now();
                }
                std::this_thread::sleep_for(std::chrono::milliseconds(250));
            }
            WriteReport();
        }

        void Reset()
        {
            for (auto& receiver : g_receivers)
            {
                receiver.type = nullptr;
                for (auto& c : receiver.counts)
                    c = 0;
                for (auto& b : receiver.bytes)
                    b = 0;
                for (auto& f : receiver.failures)
                    f = 0;
            }
            g_sentWithContext = 0;
            for (auto& c : g_sent.counts)
                c = 0;
            for (auto& b : g_sent.bytes)
                b = 0;
            g_packets = 0;
            g_bytes = 0;
            g_failures = 0;
            g_rawBytes = 0;
            g_stopTicks = 0;
            std::scoped_lock lock(g_pendingMutex);
            g_pending.clear();
        }
    }

    void Start()
    {
        Status expected = g_status.load();
        if (expected == Status::Preparing || expected == Status::Running)
            return;
        if (!g_status.compare_exchange_strong(expected, Status::Preparing))
            return;
        SetMessage({});

        // Die Suche in Minecraft dauert ein paar Sekunden: nicht im Zeichen-Thread, sonst ruckelt das Spiel.
        std::thread(
            []
            {
                std::string error;
                if (!game::packets::Install(error))
                {
                    SetMessage(error);
                    g_status = Status::Failed;
                    return;
                }
                if (g_writer.joinable())
                    g_writer.join();
                Reset();
                std::error_code ignored;
                std::filesystem::create_directories(Folder(), ignored);
                g_startTicks = Clock::now().time_since_epoch().count();
                g_rawCapturing = true;
                g_writerRunning = true;
                g_writer = std::thread(WriterLoop);
                game::packets::SetObserver(&Observe);
                game::packets::SetSentObserver(&ObserveSent);
                g_status = Status::Running;
                log::Info("Replay-Test: Paket-Diagnose läuft.");
            })
            .detach();
    }

    void Stop()
    {
        Status expected = Status::Running;
        if (!g_status.compare_exchange_strong(expected, Status::Stopped))
            return;
        game::packets::SetObserver(nullptr);
        game::packets::SetSentObserver(nullptr);
        g_rawCapturing = false;
        g_stopTicks = Clock::now().time_since_epoch().count();
        // Der Schreib-Thread schreibt den Rest und den Bericht und beendet sich dann selbst.
        g_writerRunning = false;
        log::Info("Replay-Test: Paket-Diagnose beendet ({} Pakete).", g_packets.load());
    }

    Status GetStatus() { return g_status.load(); }

    std::string Message()
    {
        std::scoped_lock lock(g_messageMutex);
        return g_message;
    }

    Summary GetSummary()
    {
        Summary summary;
        summary.seconds = Seconds();
        summary.packets = g_packets.load();
        summary.bytes = g_bytes.load();
        summary.rawBytes = g_rawBytes.load();
        summary.failures = g_failures.load();
        summary.rawCapturing = g_rawCapturing.load();
        for (const auto& receiver : g_receivers)
            if (receiver.type.load() && receiver.counts[kStartGame].load() > 0)
                summary.startGameSeen = true;
        return summary;
    }

    std::string ResultFolder()
    {
        const auto text = Folder().u8string();
        return std::string(text.begin(), text.end());
    }
}
