# Just Short It

[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/)
[![Tests](https://img.shields.io/github/actions/workflow/status/sneakpodbob/just-short-it/tests.yml?branch=main&style=for-the-badge&label=tests)](https://github.com/sneakpodbob/just-short-it/actions/workflows/tests.yml)
[![GHCR](https://img.shields.io/badge/ghcr-package-2496ED?style=for-the-badge&logo=github)](https://github.com/sneakpodbob/just-short-it/pkgs/container/just-short-it)

## Table of Contents

- [German](#german)
  - [Änderungen zum Upstream-Projekt](#änderungen-zum-upstream-projekt)
  - [Architektur](#architektur)
  - [Voraussetzungen](#voraussetzungen)
  - [Schnellstart (Lokale Entwicklung)](#schnellstart-lokale-entwicklung)
  - [Konfigurations-Referenz](#konfigurations-referenz)
  - [Laufzeitmodi (Development vs. Production)](#laufzeitmodi-development-vs-production)
  - [Authentifizierung und Zugriff](#authentifizierung-und-zugriff)
  - [Redirect-Lebenszyklus und Wartung](#redirect-lebenszyklus-und-wartung)
  - [Sass](#sass)
  - [Tests und CI](#tests-und-ci)
  - [Um Just Short It einfach in einem Container zu starten](#um-just-short-it-einfach-in-einem-container-zu-starten)
  - [In Docker Compose](#in-docker-compose)
  - [SQLite-Persistenz](#sqlite-persistenz)
  - [Reverse Proxy und Forwarded Headers](#reverse-proxy-und-forwarded-headers)
  - [Sicherheits-Hinweise](#sicherheits-hinweise)
  - [HTTPS](#https)
  - [Lizenz und Namensnennung](#lizenz-und-namensnennung)
- [English](#english)
  - [Changes compared to upstream](#changes-compared-to-upstream)
  - [Architecture](#architecture)
  - [Prerequisites](#prerequisites)
  - [Quick Start (Local Development)](#quick-start-local-development)
  - [Configuration Reference](#configuration-reference)
  - [Runtime Modes (Development vs Production)](#runtime-modes-development-vs-production)
  - [Authentication and Access](#authentication-and-access)
  - [Redirect Lifecycle and Maintenance](#redirect-lifecycle-and-maintenance)
  - [Sass](#sass-1)
  - [Tests and CI](#tests-and-ci)
  - [To simply run Just Short It in a container](#to-simply-run-just-short-it-in-a-container)
  - [In Docker Compose](#in-docker-compose-1)
  - [SQLite persistence](#sqlite-persistence)
  - [Reverse proxy and forwarded headers](#reverse-proxy-and-forwarded-headers)
  - [Security notes](#security-notes)
  - [HTTPS](#https-1)
  - [License and Attribution](#license-and-attribution)

## German

Ein einfacher Ein-Benutzer-URL-Shortener.
Dieses Projekt ist ursprünglich ein Fork von [Just Short It](https://github.com/miawinter98/just-short-it), hat sich aber mittlerweile einigermaßen davon entfernt.

### Änderungen zum Upstream-Projekt

Das ursprüngliche Projekt nutzte die Visual Studio WebCompiler-Erweiterung, um `wwwroot/css/index.sass` in CSS zu übersetzen, dies wird nun mit Sass-CLI gemacht. Weiterhin habe ich das Projekt auf .NET 11 gehoben und die Redis-Persistenz-Schicht durch SQLite ersetzt.

### Architektur

- ASP.NET Core Razor Pages für UI und Routing.
- SQLite über EF Core (`JustShortItDbContext`) als Persistenz.
- Coravel Scheduler für Aufräum- und Wartungsjobs.
- Serilog (Console Sink) für strukturierte Logs.

### Voraussetzungen

- .NET SDK 11.x
- Node.js 22.x und npm
- Optional: Docker (für Containerbetrieb)

### Schnellstart (Lokale Entwicklung)

```bash
cd just-short-it
npm ci
cd ..
dotnet run --project ./just-short-it/JustShortIt.csproj
```

Danach ist die App standardmäßig unter `http://localhost:5128` erreichbar.

Im Development-Modus werden Test-Zugangsdaten verwendet:

- Benutzername: `test`
- Passwort: `test`

### Konfigurations-Referenz

Alle App-spezifischen Umgebungsvariablen verwenden das Präfix `JSI_`.

| Konfigurationsschlüssel | Umgebungsvariable | Pflicht in Production | Standard | Beschreibung |
| --- | --- | --- | --- | --- |
| `BaseUrl` | `JSI_BaseUrl` | Ja | leer | Externe HTTPS-Basis-URL am Wurzelpfad des Hosts. |
| `Account:Username` | `JSI_Account__Username` | Ja | leer | Login-Benutzername. |
| `Account:PasswordHash` | `JSI_Account__PasswordHash` | Ja | leer | BCrypt-Hash für Passwort + Salt. |
| `Account:PasswordSalt` | `JSI_Account__PasswordSalt` | Ja | leer | Zusätzlicher Salt, der vor dem Hashing an das Passwort angehängt wird. |
| `Account:SessionVersion` | `JSI_Account__SessionVersion` | Nein | leer | Ein neuer Wert macht beim nächsten Anwendungsstart alle bestehenden Sitzungen ungültig. |
| `Sqlite:Path` | `JSI_Sqlite__Path` | Nein | `data/justshortit.db` | Pfad zur SQLite-Datei. |

Zusätzlich wichtig:

- `ASPNETCORE_URLS` steuert den Listen-Port (im Container standardmäßig `http://+:8081;http://127.0.0.1:8082`).

### Laufzeitmodi (Development vs. Production)

- Development:
  - `BaseUrl` wird dynamisch aus dem Request abgeleitet.
  - Standard-Testzugang (`test` / `test`) ist aktiv.
  - CORS erlaubt lokale Origins (`http://localhost:5128`, `https://localhost:7128`).
- Production:
  - Stelle die App am Wurzelpfad des Hosts bereit. `BaseUrl` muss eine absolute HTTPS-URL wie `https://short.example` ohne Zugangsdaten, Query oder Fragment sein.
  - Account-Credentials sind erforderlich, sonst Startfehler.
  - CORS emittiert keine Cross-Origin-Header.

### Authentifizierung und Zugriff

- Die Login-Seite ist öffentlich. Pro Client-IP sind fünf Anmeldeversuche pro Minute möglich. Weitere Versuche erhalten HTTP 429 mit `Retry-After`. Hinter einem Proxy muss der App-Port privat bleiben und der Proxy muss vom Client gesendete `X-Forwarded-For`-Werte mit der ermittelten Client-IP überschreiben.
- Passwortprüfung nutzt BCrypt über `passwort + salt` gegen den konfigurierten Hash.
- Authentifizierte Seiten:
  - URL-Verwaltung (`/Urls`)
  - Redirect-Liste (`/Redirects`)
  - Redirect-Inspektion/Löschen (`/Inspect`)
- Cookie-Verhalten:
  - Das Cookie läuft 24 Stunden nach der Anmeldung ab.
  - In Production nur sichere Cookies (`SecurePolicy=Always`)
  - Geänderte Zugangsdaten machen bestehende Sitzungen beim nächsten Anwendungsstart ungültig. Um alle Sitzungen bei gleichem Passwort zu beenden, setze `JSI_Account__SessionVersion` auf einen neuen Wert und starte die App mit der aktualisierten Konfiguration neu.
  - Nach dem Update ist einmalig eine neue Anmeldung erforderlich.

Hash für die Konfiguration erzeugen:

- Datei-basiertes Tool unter `Tools/CreateHash.cs` (ohne eigenes `.csproj`).
- Start im Repository-Root mit:

```bash
dotnet run ./Tools/CreateHash.cs
```

- Das Tool fragt interaktiv nach Salt und Passwort und gibt den BCrypt-Hash für `passwort + salt` aus.
- Es wird nichts gespeichert und nichts nach außen übertragen.

### Redirect-Lebenszyklus und Wartung

- Redirects können ablaufen. Die gewählte Laufzeit beginnt beim Erstellen, der Ablaufzeitpunkt wird in UTC gespeichert.
- Ziele müssen absolute HTTP- oder HTTPS-URLs sein. IDs dürfen weder `.` noch `..` sein und dürfen nicht mit Anwendungsrouten oder Dateien im Web-Stammverzeichnis kollidieren.
- Fehlende und abgelaufene Kurzlinks zeigen eine Hinweisseite mit HTTP-Status 404.
- Abgelaufene Redirects werden stündlich bereinigt.
- Nach Ablauf oder manuellem Löschen bleibt die ID 21 Wochen lang für neue Kurzlinks und benutzerdefinierte IDs gesperrt.
- Sobald die Sperrfrist endet, ist die ID wieder verfügbar. Die stündliche Bereinigung entfernt abgelaufene Sperren.
- Beim Update werden Sperrfristen für vorhandene Redirects anhand ihres Ablaufdatums aktualisiert. Ältere Sperren ohne zugehörigen Redirect behalten ihr gespeichertes Enddatum.
- SQLite-Wartung (`VACUUM`) läuft wöchentlich.
- Klicks auf aktive Kurzlinks werden mit ID, UTC-Zeitstempel und optionalem Referrer in SQLite gespeichert. Ein Hintergrunddienst schreibt sie stapelweise aus einer begrenzten Warteschlange im Arbeitsspeicher. Ist sie voll, warten Anfragen auf einen freien Platz, solange die Verbindung besteht. Beim regulären Beenden versucht der Dienst, alle ausstehenden Klicks zu speichern. Bei einem Absturz oder erzwungenen Stopp können ausstehende Klicks verloren gehen.
- Beim Start und einmal täglich werden Klicks, die älter als zwölf Kalendermonate sind, je Link gezählt und ihre Detailzeilen gelöscht. Die Gesamtzahl enthält auch diese älteren Klicks. Bereits erstellte Datenbanksicherungen haben eine eigene Aufbewahrungsfrist.

### Sass

```bash
cd just-short-it
npm ci
# einmalige Builds
npm run build:css
# oder waehrend der Bearbeitung von Styles weiterlaufen lassen
npm run watch:css
```

Der Sass-Einstiegspunkt (`wwwroot/css/index.sass`) verwendet Bulma 1.x und das Dart-Sass-Modulsystem (`@use`). Jeder `dotnet build`/`run`/`publish` ruft jetzt automatisch `npm run build:css` auf, sodass das Stylesheet immer vorhanden ist, bevor Razor Pages ausgeliefert werden.

### Tests und CI

Lokale Testausführung:

```bash
cd just-short-it
npm ci
cd ..
dotnet test --solution JustShortIt.slnx -c Release
```

Hinweise:

- Das Testprojekt verwendet TUnit auf .NET 11.
- Der Build der Web-App beinhaltet den CSS-Build (`npm run build:css`), daher installiert die CI vor `dotnet build` Node-Abhängigkeiten.
- GitHub Actions Workflow für Tests: `.github/workflows/tests.yml`.

### Um Just Short It einfach in einem Container zu starten

```bash
docker run -p 8081:8081 \
           --log-driver local --log-opt max-size=10m --log-opt max-file=3 \
           -e JSI_BaseUrl=<deine-url> \
           -e JSI_Account__Username=<dein-benutzername> \
           -e 'JSI_Account__PasswordHash=<bcrypt-hash>' \
           -e 'JSI_Account__PasswordSalt=<dein-salt>' \
           --health-cmd='curl -f http://127.0.0.1:8082/health/ready || exit 1' \
           --health-interval=30s \
           --health-timeout=5s \
           --health-retries=3 \
           --health-start-period=15s \
           ghcr.io/sneakpodbob/just-short-it:latest
```

Der Container lauscht auf Port `8081`. Die Health Checks nutzen den separaten Loopback-Port `8082`.

Hinweis: BCrypt-Hashes enthalten `$`. In Shells wie Bash sollte der komplette `KEY=WERT`-Ausdruck daher quotiert werden, damit `$` nicht als Variablenersetzung ausgewertet wird.

### In Docker Compose

```docker-compose
version: '3.4'

services:
  just-short-it:
    container_name: JustShortIt
    image: ghcr.io/sneakpodbob/just-short-it:latest
    ports:
      - "8081:8081"
    environment:
      JSI_BaseUrl: <deine-url>
      JSI_Account__Username: <dein-benutzername>
      JSI_Account__PasswordHash: $$2b$$12$$<bcrypt-hash-rest>
      JSI_Account__PasswordSalt: <dein-salt>
    logging:
      driver: local
      options:
        max-size: "10m"
        max-file: "3"
    healthcheck:
      test: ["CMD", "curl", "-f", "http://127.0.0.1:8082/health/ready"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 15s
```

Wichtig: Für Docker Compose müssen die `$`-Zeichen im BCrypt-Hash als `$$` geschrieben werden. Die Variante mit einfachen Anführungszeichen hat sich hier als nicht zuverlässig erwiesen; nur das Verdoppeln der `$`-Zeichen verhindert, dass Compose Teile des Hashs entfernt oder als Variablenersetzung behandelt.

### SQLite-Persistenz

Just Short It speichert Redirects in einer SQLite-Datenbank.

Standardmässig wird die Datenbank relativ zum Anwendungsverzeichnis unter `data/justshortit.db` erstellt.
Das kann über die Umgebungsvariable `JSI_Sqlite__Path` überschrieben werden.

In Containern wird `/app/data` als Volume bereitgestellt und `JSI_Sqlite__Path` ist standardmässig auf `/app/data/justshortit.db` gesetzt. Wenn Redirects über Container-Neustarts hinweg erhalten bleiben sollen muss dieses Volume auf den Host gemountet werden.

Das einfachste Compose-Setup sieht so aus:

```docker-compose
version: '3.4'

services:
  just-short-it:
    container_name: JustShortIt
    image: ghcr.io/sneakpodbob/just-short-it:latest
    ports:
      - "8081:8081"
    environment:
      JSI_BaseUrl: <deine-url>
      JSI_Account__Username: <dein-benutzername>
      JSI_Account__PasswordHash: $$2b$$12$$<bcrypt-hash-rest>
      JSI_Account__PasswordSalt: <dein-salt>
      JSI_Sqlite__Path: /app/data/justshortit.db
    volumes:
      - jsi-data:/app/data
    logging:
      driver: local
      options:
        max-size: "10m"
        max-file: "3"
    healthcheck:
      test: ["CMD", "curl", "-f", "http://127.0.0.1:8082/health/ready"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 15s

volumes:
  jsi-data:
```

### Reverse Proxy und Forwarded Headers

Die App ist auf Betrieb hinter einem Reverse Proxy ausgelegt:

- verarbeitet `X-Forwarded-For`, `X-Forwarded-Proto` und `X-Forwarded-Host`
- vertraut auf einen Proxy-Hop (`ForwardLimit = 1`)
- TLS-Terminierung soll am Proxy erfolgen (z. B. NGINX, Traefik, Caddy)

`/health/live` und `/health/ready` sind nur unter `http://127.0.0.1:8082` erreichbar und geben ausschließlich den HTTP-Status zurück. Liveness prüft, ob die App antwortet. Readiness prüft, ob die Redirect-Tabelle lesbar ist. Im Docker-Betrieb läuft der Health Check im Container. Wenn du `ASPNETCORE_URLS` überschreibst, füge `http://127.0.0.1:8082` zu den Adressen hinzu und leite den Proxy weiterhin auf den App-Port `8081`.

Die App schreibt Betriebsereignisse auf die Konsole. Die Docker-Beispiele begrenzen die Logs mit dem `local`-Treiber auf drei Dateien à 10 MB. Verwende denselben `logging`-Block für den Proxy-Container und erstelle bestehende Container mit der neuen Konfiguration neu. Deaktiviere für diese Domain das Proxy-Zugriffslog, bei NGINX etwa mit `access_log off;` im betreffenden `server`-Block. Bei einem Proxy auf dem Host rotiere die verbleibenden Fehlerlogs täglich, behalte drei Generationen und lass den Proxy seine Logdateien nach dem Rotieren neu öffnen. [Docker-Logrotation](https://docs.docker.com/engine/logging/drivers/local/) · [NGINX-Zugriffslogs](https://nginx.org/en/docs/http/ngx_http_log_module.html) · [NGINX-Logrotation](https://nginx.org/en/docs/control.html#logs)

### Sicherheits-Hinweise

- CSP mit Request-gebundenem Nonce für Skripte
- `X-Frame-Options: DENY`
- `X-Content-Type-Options: nosniff`
- `Referrer-Policy: no-referrer`
- `Permissions-Policy` für nicht genutzte Browser-APIs
- `Cross-Origin-Opener-Policy` und `Cross-Origin-Resource-Policy`
- HSTS in Production

### HTTPS

Just Short It! unterstützt kein HTTPS. Im Hosting sollte daher ein Reverse Proxy verwendet werden der SSL übernimmt.

### Lizenz und Namensnennung

Weiterhin unter [MIT License](LICENSE)

Basierend auf Just Short It von [Mia Winter](https://miawinter.de/), lizenziert unter der [MIT License](https://en.wikipedia.org/wiki/MIT_License).  
Just Short It verwendet [Bulma](https://bulma.io/) fuer das Styling; Bulma ist unter der [MIT License](https://github.com/jgthms/bulma/blob/master/LICENSE) lizenziert.

---

## English

An easy single-user URL shortener.
This project originally started as a fork of [Just Short It](https://github.com/miawinter98/just-short-it), but has drifted from it to a fair degree.

### Changes compared to upstream

The original project used the Visual Studio WebCompiler extension to compile `wwwroot/css/index.sass` into CSS, this is now handled via Sass CLI. I also upgraded the project to .NET 11 and replaced the Redis persistence layer with SQLite.

### Architecture

- ASP.NET Core Razor Pages for UI and routing.
- SQLite via EF Core (`JustShortItDbContext`) for persistence.
- Coravel scheduler for cleanup and maintenance jobs.
- Serilog (console sink) for structured logging.

### Prerequisites

- .NET SDK 11.x
- Node.js 22.x and npm
- Optional: Docker (for containerized runs)

### Quick Start (Local Development)

```bash
cd just-short-it
npm ci
cd ..
dotnet run --project ./just-short-it/JustShortIt.csproj
```

After startup, the app is available at `http://localhost:5128` by default.

In Development mode, built-in test credentials are used:

- Username: `test`
- Password: `test`

### Configuration Reference

All app-specific environment variables use the `JSI_` prefix.

| Configuration key | Environment variable | Required in Production | Default | Description |
| --- | --- | --- | --- | --- |
| `BaseUrl` | `JSI_BaseUrl` | Yes | empty | Public HTTPS base URL at the host root. |
| `Account:Username` | `JSI_Account__Username` | Yes | empty | Login username. |
| `Account:PasswordHash` | `JSI_Account__PasswordHash` | Yes | empty | BCrypt hash of password + salt. |
| `Account:PasswordSalt` | `JSI_Account__PasswordSalt` | Yes | empty | Additional salt appended to password before hashing. |
| `Account:SessionVersion` | `JSI_Account__SessionVersion` | No | empty | A new value revokes all existing sessions when the app next starts. |
| `Sqlite:Path` | `JSI_Sqlite__Path` | No | `data/justshortit.db` | Path to the SQLite database file. |

Also important:

- `ASPNETCORE_URLS` controls the listen address (inside container defaults to `http://+:8081;http://127.0.0.1:8082`).

### Runtime Modes (Development vs Production)

- Development:
  - `BaseUrl` is derived dynamically from the incoming request.
  - Built-in test credentials (`test` / `test`) are active.
  - CORS allows local origins (`http://localhost:5128`, `https://localhost:7128`).
- Production:
  - Deploy the app at the host root. `BaseUrl` must be an absolute HTTPS URL such as `https://short.example` without credentials, a query, or a fragment.
  - Account credentials are required, otherwise startup fails.
  - CORS emits no cross-origin headers.

### Authentication and Access

- The login page is public. Each client IP can submit five login attempts per minute. Further attempts receive HTTP 429 with `Retry-After`. Behind a proxy, keep the app port private and have the proxy overwrite any client-supplied `X-Forwarded-For` with the verified client address.
- Password verification uses BCrypt against configured `password + salt`.
- Authenticated pages:
  - URL management (`/Urls`)
  - Redirect list (`/Redirects`)
  - Redirect inspection/deletion (`/Inspect`)
- Cookie behavior:
  - The cookie expires 24 hours after sign-in.
  - Secure cookies in Production (`SecurePolicy=Always`)
  - Changing credentials revokes existing sessions when the app next starts. To revoke all sessions while keeping the same password, set `JSI_Account__SessionVersion` to a new value and restart the app with the updated configuration.
  - Existing sessions require one fresh sign-in after this update.

Generate a hash for configuration:

- File-based helper under `Tools/CreateHash.cs` (no dedicated `.csproj` needed).
- Run it from the repository root:

```bash
dotnet run ./Tools/CreateHash.cs
```

- The tool interactively asks for salt and password, then prints the BCrypt hash for `password + salt`.
- Nothing is stored and nothing is sent anywhere.

### Redirect Lifecycle and Maintenance

- Redirects may expire. The selected lifetime starts when the link is created, and the expiration is stored in UTC.
- Destinations must be absolute HTTP or HTTPS URLs. IDs cannot be `.` or `..` or collide with app routes or files at the web root.
- Missing and expired short links show a friendly page with HTTP status 404.
- Expired redirects are cleaned hourly.
- After expiry or manual deletion, the ID is reserved for 21 weeks. This applies to generated IDs and custom aliases.
- The ID becomes reusable as soon as the cooldown ends. Hourly cleanup removes expired reservations.
- On upgrade, cooldowns for existing redirects are recalculated from their expiry dates. Older reservations whose redirects are already gone keep their stored deadlines.
- SQLite maintenance (`VACUUM`) runs weekly.
- Clicks on active short links are stored in SQLite with the link ID, UTC timestamp, and optional referrer. A background service writes them in batches from a bounded in-memory queue. If it fills, requests wait for space while the client is connected. On graceful shutdown the service tries to save the remaining clicks. A crash or forced stop can lose pending clicks.
- On startup and once a day, the app folds clicks older than 12 calendar months into a count per link and deletes their detail rows. These clicks remain in the all-time totals. Existing database backups have their own retention policy.

### Sass

```bash
cd just-short-it
npm ci
# one-off builds
npm run build:css
# or keep it running while editing styles
npm run watch:css
```

The Sass entry point (`wwwroot/css/index.sass`) targets Bulma 1.x and the Dart Sass module system (`@use`). Every `dotnet build`/`run`/`publish` now calls `npm run build:css` automatically, so the stylesheet always exists before Razor pages are served.

### Tests and CI

Run tests locally:

```bash
cd just-short-it
npm ci
cd ..
dotnet test --solution JustShortIt.slnx -c Release
```

Notes:

- The test project uses TUnit on .NET 11.
- Building the web project includes CSS compilation (`npm run build:css`), so CI installs Node dependencies before `dotnet build`.
- GitHub Actions test workflow: `.github/workflows/tests.yml`.

### To simply run Just Short It in a container

```bash
docker run -p 8081:8081 \
           --log-driver local --log-opt max-size=10m --log-opt max-file=3 \
           -e JSI_BaseUrl=<your-url> \
           -e JSI_Account__Username=<your-username> \
           -e 'JSI_Account__PasswordHash=<bcrypt-hash>' \
           -e 'JSI_Account__PasswordSalt=<your-salt>' \
           --health-cmd='curl -f http://127.0.0.1:8082/health/ready || exit 1' \
           --health-interval=30s \
           --health-timeout=5s \
           --health-retries=3 \
           --health-start-period=15s \
           ghcr.io/sneakpodbob/just-short-it:latest
```

The container serves the app on port `8081`. Health checks use the separate loopback port `8082`.

Note: BCrypt hashes contain `$`. In shells such as Bash, quote the full `KEY=VALUE` expression so `$` is passed through literally instead of being treated as variable interpolation.

### In Docker Compose

```docker-compose
version: '3.4'

services:
  just-short-it:
    container_name: JustShortIt
    image: ghcr.io/sneakpodbob/just-short-it:latest
    ports:
      - "8081:8081"
    environment:
      JSI_BaseUrl: <your-url>
      JSI_Account__Username: <your-username>
      JSI_Account__PasswordHash: $$2b$$12$$<bcrypt-hash-rest>
      JSI_Account__PasswordSalt: <your-salt>
    logging:
      driver: local
      options:
        max-size: "10m"
        max-file: "3"
    healthcheck:
      test: ["CMD", "curl", "-f", "http://127.0.0.1:8082/health/ready"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 15s
```

Important: In Docker Compose, the `$` characters in a BCrypt hash must be written as `$$`. Using single quotes around the hash did not reliably work here; doubling the `$` characters was the only reliable way to stop Compose from stripping parts of the hash or treating them as variable interpolation.

### SQLite persistence

Just Short It stores redirects in a SQLite database.

By default the database is created at `data/justshortit.db` relative to the application directory.
This can be overridden via the `JSI_Sqlite__Path` environment variable.

In containers, `/app/data` is exposed as a volume and `JSI_Sqlite__Path` defaults to `/app/data/justshortit.db`. If redirects should survive container restarts, this volume must be mounted to the host.

The simplest compose setup looks like this:

```docker-compose
version: '3.4'

services:
  just-short-it:
    container_name: JustShortIt
    image: ghcr.io/sneakpodbob/just-short-it:latest
    ports:
      - "8081:8081"
    environment:
      JSI_BaseUrl: <your-url>
      JSI_Account__Username: <your-username>
      JSI_Account__PasswordHash: $$2b$$12$$<bcrypt-hash-rest>
      JSI_Account__PasswordSalt: <your-salt>
      JSI_Sqlite__Path: /app/data/justshortit.db
    volumes:
      - jsi-data:/app/data
    logging:
      driver: local
      options:
        max-size: "10m"
        max-file: "3"
    healthcheck:
      test: ["CMD", "curl", "-f", "http://127.0.0.1:8082/health/ready"]
      interval: 30s
      timeout: 5s
      retries: 3
      start_period: 15s

volumes:
  jsi-data:
```

### Reverse proxy and forwarded headers

The app is designed to run behind a reverse proxy:

- handles `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host`
- trusts one proxy hop (`ForwardLimit = 1`)
- expects TLS termination at the proxy (for example NGINX, Traefik, Caddy)

`/health/live` and `/health/ready` are only available at `http://127.0.0.1:8082` and return the HTTP status alone. Liveness checks that the app responds. Readiness checks that SQLite can read the redirect table. Docker runs the probe inside the container. If you override `ASPNETCORE_URLS`, include `http://127.0.0.1:8082` and keep the proxy pointed at the app listener on port `8081`.

The app writes operational events to stdout. The Docker examples use the `local` driver to retain three files of up to 10 MB per container. Apply the same `logging` block to a containerized proxy and recreate any existing containers to pick up the settings. Disable the proxy access log for this hostname, for example with `access_log off;` in its NGINX `server` block. For a host-based proxy, rotate remaining error logs daily, retain three rotations, and have the proxy reopen the files after rotation. [Docker log rotation](https://docs.docker.com/engine/logging/drivers/local/) · [NGINX access logging](https://nginx.org/en/docs/http/ngx_http_log_module.html) · [NGINX log rotation](https://nginx.org/en/docs/control.html#logs)

### Security notes

- CSP with a per-request script nonce
- `X-Frame-Options: DENY`
- `X-Content-Type-Options: nosniff`
- `Referrer-Policy: no-referrer`
- `Permissions-Policy` for unused browser capabilities
- `Cross-Origin-Opener-Policy` and `Cross-Origin-Resource-Policy`
- HSTS in Production

### HTTPS

Just Short It! does not support HTTPS. For hosting, you should therefore use a reverse proxy that terminates SSL.

### License and Attribution

Still under [MIT License](LICENSE)

Based on Just Short It by [Mia Winter](https://miawinter.de/), licensed under the [MIT License](https://en.wikipedia.org/wiki/MIT_License).  
Just Short It uses [Bulma](https://bulma.io/) for styling; Bulma is licensed under the [MIT License](https://github.com/jgthms/bulma/blob/master/LICENSE).
