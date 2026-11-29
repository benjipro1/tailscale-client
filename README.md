# Tailscale Client
A modern, WinUI3-based Tailscale client for Windows.

This project was born out of wanting to mess around with WinUI3, and the fact that the Tailscale Windows client looks... not great compared to MacOS.
It aims to provide a modern, clean, and feature-rich Tailscale client for Windows while being fully open source, unlike the official one.

> [!NOTE]
> This is a fork of [uwu/tailscale-client](https://github.com/uwu/tailscale-client). It adds device search, an app theme setting and a few fixes, and publishes its own releases and updates.

> [!IMPORTANT]
> Not all features (even somewhat basic ones!) are implemented at this time. This is a work in progress.

> [!WARNING]
> This does not replace the Tailscale daemon. This is just the client UI meant to replace/integrate the Tailscale tray icon app.

## Features
- [x] Account switching
- [x] Full login flow, supporting custom control servers such as headscale instances
- [x] QR code logins
- [x] Netmap view (devices page)
- [x] Device search (by name, MagicDNS name, IP or OS)
- [x] Device details and copy (such as IP, domain, etc.)
- [x] Exit nodes
- [x] Settings (Run unattended, allow Tailscale DNS, accept subnets)
- [x] Light, dark or system app theme
- [ ] Taildrop

### Preview

<p style="display:flex;justify-content:center;column-gap:8%;">
  <img style="text-align:center" src="Publishing/login.png" width="30%" />
  <img style="text-align:center" src="Publishing/preview.png" width="30%" />
</p>

## Installation

Grab the installer for [x64](https://github.com/benjipro1/tailscale-client/releases/latest/download/TailscaleClient-win-x64-Setup.exe) or [arm64](https://github.com/benjipro1/tailscale-client/releases/latest/download/TailscaleClient-win-arm64-Setup.exe) from the [latest release](https://github.com/benjipro1/tailscale-client/releases/latest).
Installed versions update automatically from this repository's releases.
Portable versions are also available in [releases](https://github.com/benjipro1/tailscale-client/releases/latest) without automatic updates.

## Building and running
0. Prerequisites
   - Visual Studio 2022
   - Windows 10 21H1 or later
   - Windows SDK 22000.194 or later
   - Windows App SDK 1.7
   - .NET 8.0 SDK
1. Clone the repository
2. Open the solution in Visual Studio 2022
3. Build the solution and run

Visual Studio is optional: with only the .NET 8.0 SDK you can build from the command line with
`dotnet msbuild TailscaleClient.csproj -t:Build -p:Platform=x64 -p:Configuration=Debug`
and run `bin\x64\Debug\net8.0-windows10.0.22000.0\TailscaleClient.exe`.

> [!WARNING]
> To install manually, you will need to sideload the msix package. This means building the package, publishing locally (either via the Create App Package wizard or the Publish wizard).
> You MUST install the certificate you used to sign the package on your device, or it will not install.

## Contributing
Contributions are welcome! Please open an issue or pull request if you have any suggestions or changes.

## License
This project is licensed under the MIT License. See the `LICENSE` file for more information.

## Acknowledgements
- [uwu/tailscale-client](https://github.com/uwu/tailscale-client), the original project this fork is based on
- [Tailscale](https://tailscale.com), for making Tailscale open-source
- [QRCoder](https://github.com/codebude/QRCoder), used to generate the QRs for login
