<div align="center">

<img src="docs/images/logo.png" width="96" alt="DevYar logo">

# DevYar

**A small, fast, open source web development environment for Windows.**<br>
Apache, PHP, MySQL and phpMyAdmin with trusted HTTPS, plus Python and Node.js projects. No license nag screens.

![Version](https://img.shields.io/badge/version-0.1-7c6cff)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-2fcb8a)
![License](https://img.shields.io/badge/license-MIT-blue)

### [⬇ Download DevYar-Setup.exe](../../releases/latest)

<img src="docs/images/projects.png" width="820" alt="DevYar projects screen">

</div>

## Why DevYar

- **Drop a folder, get a site.** Every folder of your projects folder is served at `https://<folder>.localhost/`.
- **HTTPS that just works.** A certificate authority is made on your own computer; browsers show no warning.
- **Ready after install.** Apache, PHP 8.5, MySQL 8.4 LTS and phpMyAdmin are inside the installer.
- **Private by default.** Servers listen on `127.0.0.1` and `::1` only.
- **Small.** One native window, no Electron, no background services, no administrator rights.

## What it runs

| Project | How it is recognised | What happens |
|---|---|---|
| PHP, Laravel, Symfony, WordPress | `index.php`, `artisan`, `composer.json` | Served by Apache; `public/` is the web root |
| React, Vue, Angular, Next.js, Node | `package.json` | **Run** starts the dev server; a finished `dist/` or `build/` is served by Apache |
| Django, Flask, FastAPI, Python | `manage.py`, `requirements.txt`, `pyproject.toml` | **Run** creates `.venv`, installs the packages and starts the server |
| Go, .NET, Rails, Docker Compose | `go.mod`, `*.csproj`, `bin/rails`, `compose.yaml` | **Run** starts it with the tools installed on your computer |
| Static sites | `index.html` | Served by Apache |
| Anything else | a `devyar.run` file with one command | **Run** shows the command, then starts it |

## Features

| | |
|---|---|
| **Versions** | Switch PHP, Apache and MySQL; download new PHP and phpMyAdmin versions from the app |
| **PHP** | Turn extensions on and off, add them from a file or php.net, set memory, upload size and time zone |
| **Add-ons** | Composer, Node.js, Python, Mailpit (catches outgoing mail), Redis |
| **Databases** | phpMyAdmin at `https://pma.localhost/`, one click backup and restore |
| **New project** | Empty PHP, Laravel, Symfony, WordPress, React, Django |
| **Comfort** | Terminal with the right tools on the PATH, port conflict solver, dark and light theme, tray icon |

<div align="center">
<img src="docs/images/php.png" width="405" alt="PHP settings"> <img src="docs/images/tools.png" width="405" alt="Tools">
</div>

## Quick start

1. Download `DevYar-Setup.exe` from the [latest release](../../releases/latest) and run it.
   It is not code signed yet, so Windows SmartScreen may warn: choose **More info**, then **Run anyway**.
2. When Windows asks about the certificate, choose **Yes**.
3. Create a folder in your projects folder and open `https://<folder>.localhost/`.

**Requirements:** Windows 10 or 11 (64-bit) and the latest
[Microsoft Visual C++ Redistributable](https://aka.ms/vc14/vc_redist.x64.exe).

## New PHP, MySQL, Apache versions

Step by step: [docs/ADDING-VERSIONS.md](docs/ADDING-VERSIONS.md).

## Build from source

No SDK needed: DevYar is built with the C# compiler that ships with Windows.

```bat
build.bat          :: builds DevYar.exe
build.bat test     :: runs the tests (needs a PHP in bin\php, or DEVYAR_PHP)
build.bat setup    :: builds dist\DevYar-Setup.exe from the components in bin\ and apps\
```

## Security notes

- This is a development environment: the MySQL `root` user has no password. Do not expose it.
- TLS 1.3 by default (`tls12=1` in `devyar.ini` also allows 1.2 for old local tools).
- PHP, phpMyAdmin, Composer, Node.js, Python, Mailpit and Redis downloads are checked against a published
  checksum (WordPress: SHA-1). PHP extensions from php.net publish none and rely on HTTPS.
- **Run** executes the project's own scripts, as `npm run dev` or `python manage.py runserver` would:
  run only projects you trust.

## License

[MIT](LICENSE). The bundled servers keep their own licenses: see [third-party software](THIRD-PARTY.md).
