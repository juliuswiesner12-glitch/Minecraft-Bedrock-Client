// Command kairo-nethernet-bridge lässt Minecraft Bedrock (ab 1.26.60) mit dem Replay-Server
// des Kairo Clients sprechen.
//
// Hintergrund: Seit 1.26.60 verbindet sich Minecraft für Windows mit Servern über "NetherNet"
// (HTTP-Anmeldung unter /v1/join + WebRTC-Datenkanäle) statt über RakNet. Der Replay-Server im
// Kairo Client (C#) spricht RakNet. Dieses kleine Programm sitzt dazwischen:
//
//	Minecraft ──NetherNet (HTTP + WebRTC)──► Brücke ──RakNet (UDP, nur 127.0.0.1)──► Replay-Server
//
// Es reicht die Minecraft-Batches unverändert weiter. Einziger Unterschied der Formate: RakNet setzt
// vor jeden Batch das Byte 0xFE, NetherNet nicht. Verschlüsselung gibt es auf keiner Seite
// (NetherNet ist durch DTLS bereits verschlüsselt, der Replay-Server verschlüsselt nie).
//
// Die eigentliche NetherNet-Technik kommt aus der quelloffenen Bibliothek go-nethernet (df-mc, MIT),
// die auch andere Projekte mit dem echten Minecraft nutzen. Der Aufbau orientiert sich an
// github.com/sirelves/bedrock-nethernet-bridge (MIT).
//
// Das Programm beendet sich selbst, sobald der Kairo Client es beendet oder seine Eingabe schließt.
package main

import (
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"encoding/pem"
	"errors"
	"flag"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"time"

	"github.com/df-mc/go-nethernet"
	"github.com/df-mc/go-nethernet/endpoint"
	"github.com/pion/ice/v4"
	"github.com/pion/webrtc/v4"
	"github.com/sandertv/go-raknet"
)

// version wird beim Bauen gesetzt: -ldflags "-X main.version=...".
var version = "dev"

type config struct {
	// httpAddr: TCP-Adresse für die NetherNet-Anmeldung (/v1/join). Minecraft verbindet sich hierhin.
	httpAddr string
	// upstream: der RakNet-Replay-Server im Kairo Client.
	upstream string
	// keyFile: dauerhafter Schlüssel der Server-Identität. Minecraft merkt ihn sich beim ersten Mal
	// ("Trust on first use"); ein neuer Schlüssel bei jedem Start würde jedes Mal nachfragen.
	keyFile string
}

func main() {
	var cfg config
	flag.StringVar(&cfg.httpAddr, "http", "127.0.0.1:19140", "TCP-Adresse für die NetherNet-Anmeldung (/v1/join)")
	flag.StringVar(&cfg.upstream, "upstream", "127.0.0.1:19140", "RakNet-Replay-Server (UDP)")
	flag.StringVar(&cfg.keyFile, "key", "nethernet-identity.pem", "Datei mit dem Schlüssel der Server-Identität")
	debug := flag.Bool("debug", false, "ausführliches Protokoll (ICE/DTLS/SCTP)")
	showVersion := flag.Bool("version", false, "Version ausgeben und beenden")
	flag.Parse()

	if *showVersion {
		fmt.Println("kairo-nethernet-bridge", version)
		return
	}

	level := slog.LevelInfo
	if *debug {
		level = slog.LevelDebug
	}
	log := slog.New(slog.NewTextHandler(os.Stdout, &slog.HandlerOptions{Level: level}))

	// Beenden, wenn der Kairo Client die Eingabe schließt (z. B. weil er beendet wurde).
	go func() {
		_, _ = io.Copy(io.Discard, os.Stdin)
		log.Info("Eingabe geschlossen, Brücke wird beendet")
		os.Exit(0)
	}()

	if err := run(log, cfg); err != nil {
		log.Error("Brücke beendet mit Fehler", "err", err)
		os.Exit(1)
	}
}

func run(log *slog.Logger, cfg config) error {
	key, err := loadOrCreateKey(cfg.keyFile)
	if err != nil {
		return fmt.Errorf("Schlüssel der Server-Identität: %w", err)
	}

	// WebRTC-Einstellungen: nur IPv4/UDP. Kandidaten auch für 127.0.0.1 ("Loopback"), weil Minecraft
	// auf demselben PC läuft. Die übrigen Adressen des PCs bleiben drin, damit ICE einen Weg findet,
	// egal welche Adresse Minecraft für die Prüfungen benutzt. mDNS-Namen sind aus, damit im
	// Angebot echte Adressen stehen.
	var se webrtc.SettingEngine
	se.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
	se.SetIncludeLoopbackCandidate(true)
	se.SetICEMulticastDNSMode(ice.MulticastDNSModeDisabled)
	api := webrtc.NewAPI(webrtc.WithSettingEngine(se))

	handler := endpoint.HandlerConfig{Logger: log}.New()
	listener, err := nethernet.ListenConfig{
		Log: log,
		API: api,
		IssueServerIdentity: func(context.Context) (*nethernet.Identity, error) {
			return nethernet.ServerIdentity(key, "self")
		},
	}.Listen(handler)
	if err != nil {
		return fmt.Errorf("NetherNet-Listener: %w", err)
	}

	tcp, err := net.Listen("tcp", cfg.httpAddr)
	if err != nil {
		return fmt.Errorf("TCP-Port für die Anmeldung: %w", err)
	}
	server := &http.Server{
		Handler:           logRequests(log, handler),
		ReadHeaderTimeout: 5 * time.Second,
		ReadTimeout:       10 * time.Second,
		IdleTimeout:       30 * time.Second,
	}
	go func() {
		if err := server.Serve(tcp); err != nil && !errors.Is(err, http.ErrServerClosed) {
			log.Error("HTTP-Server beendet", "err", err)
			os.Exit(1)
		}
	}()

	log.Info("NetherNet-Brücke bereit", "version", version, "http", cfg.httpAddr, "upstream", cfg.upstream)
	go syncStatus(log, handler, cfg.upstream)

	for {
		c, err := listener.Accept()
		if err != nil {
			return fmt.Errorf("Verbindung annehmen: %w", err)
		}
		go relay(log, cfg, c.(*nethernet.Conn))
	}
}

// logRequests schreibt jede HTTP-Anfrage ins Protokoll. Daran sieht man, ob Minecraft den Server findet.
func logRequests(log *slog.Logger, next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		log.Info("HTTP-Anfrage von Minecraft", "method", r.Method, "path", r.URL.Path, "from", r.RemoteAddr)
		next.ServeHTTP(w, r)
	})
}

// syncStatus übernimmt Name und Version aus dem RakNet-"Pong" des Replay-Servers für die Serverliste.
func syncStatus(log *slog.Logger, h *endpoint.Handler, upstream string) {
	warned := false
	for {
		if pong, err := raknet.PingTimeout(upstream, 3*time.Second); err == nil {
			h.PongData(pong)
			warned = false
		} else if !warned {
			log.Warn("Replay-Server antwortet nicht auf Ping", "err", err)
			warned = true
		}
		time.Sleep(5 * time.Second)
	}
}

// relay verbindet eine NetherNet-Verbindung von Minecraft mit einer neuen RakNet-Verbindung zum Replay-Server
// und reicht die Batches in beide Richtungen weiter.
func relay(log *slog.Logger, cfg config, nn *nethernet.Conn) {
	log = log.With("minecraft", nn.RemoteAddr().String())
	log.Info("Minecraft über NetherNet verbunden")

	rk, err := raknet.DialTimeout(cfg.upstream, 10*time.Second)
	if err != nil {
		log.Error("Replay-Server nicht erreichbar", "err", err)
		_ = nn.Close()
		return
	}
	log.Info("Weiterleitung zum Replay-Server steht")

	done := make(chan error, 2)

	// Minecraft → Replay-Server: 0xFE davorsetzen.
	go func() {
		for {
			pk, err := nn.ReadPacket()
			if err != nil {
				done <- fmt.Errorf("Minecraft-Seite geschlossen: %w", err)
				return
			}
			buf := make([]byte, 0, len(pk)+1)
			buf = append(buf, 0xfe)
			buf = append(buf, pk...)
			if _, err := rk.Write(buf); err != nil {
				done <- fmt.Errorf("an Replay-Server senden: %w", err)
				return
			}
		}
	}()

	// Replay-Server → Minecraft: 0xFE entfernen.
	go func() {
		for {
			pk, err := rk.ReadPacket()
			if err != nil {
				done <- fmt.Errorf("Replay-Server-Seite geschlossen: %w", err)
				return
			}
			if len(pk) == 0 || pk[0] != 0xfe {
				continue // keine Minecraft-Daten
			}
			if _, err := nn.Write(pk[1:]); err != nil {
				done <- fmt.Errorf("an Minecraft senden: %w", err)
				return
			}
		}
	}()

	err = <-done
	_ = nn.Close()
	_ = rk.Close()
	log.Info("Verbindung beendet", "grund", err)
}

// loadOrCreateKey lädt den Schlüssel der Server-Identität oder legt einen neuen an (ECDSA P-384, wie Minecraft).
func loadOrCreateKey(path string) (*ecdsa.PrivateKey, error) {
	if b, err := os.ReadFile(path); err == nil {
		block, _ := pem.Decode(b)
		if block == nil {
			return nil, errors.New("ungültige PEM-Datei: " + path)
		}
		return x509.ParseECPrivateKey(block.Bytes)
	}
	key, err := ecdsa.GenerateKey(elliptic.P384(), rand.Reader)
	if err != nil {
		return nil, err
	}
	der, err := x509.MarshalECPrivateKey(key)
	if err != nil {
		return nil, err
	}
	if dir := filepath.Dir(path); dir != "" {
		_ = os.MkdirAll(dir, 0o700)
	}
	if err := os.WriteFile(path, pem.EncodeToMemory(&pem.Block{Type: "EC PRIVATE KEY", Bytes: der}), 0o600); err != nil {
		return nil, err
	}
	return key, nil
}
