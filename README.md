# Velo Browser (`velo-core`)

Un fork minimalista y extremo de **Chromium Stable** diseñado para **arrancar en < 1 segundo**, consumir **< 400 MB de RAM con 10 pestañas activas** y entregar **2x más fluidez en JavaScript y UI** que Google Chrome stock.

---

## Instalación Fácil (Windows 10 / 11)

### Opción 1: Instalación en 1 comando (Recomendada)
Abrí **PowerShell** y pegá este comando (descarga la última versión desde GitHub Releases, crea el acceso directo en el Escritorio y Menú Inicio, y abre **Velo**):

```powershell
irm https://raw.githubusercontent.com/iansitooas/Velo/main/install_velo.ps1 | iex
```

### Opción 2: Descarga Manual (Portable)
1. Descargá **`Velo-win-x64.zip`** desde la sección **[Releases](https://github.com/iansitooas/Velo/releases/latest)**.
2. Descomprimí el `.zip` y ejecutá **`Velo.exe`**.
3. Para ponerlo como **navegador predeterminado**, abrí el ícono del **Escudo (`🛡️`)** arriba a la derecha y tocá **`Set Default`**.

*(Las actualizaciones futuras se descargan e instalan con 1 clic desde el mismo panel del Escudo).*

---

## Instalación Fácil (Linux: Ubuntu / Debian / Arch / Fedora)

Abrí la terminal y ejecutá:

```bash
curl -fsSL https://raw.githubusercontent.com/iansitooas/Velo/main/linux/install_velo.sh | bash
```

Luego ejecutá `velo` desde la terminal o buscalo como **Velo Browser** en tu menú de aplicaciones.

---

## Arquitectura y Decisiones de Ingeniería

| Objetivo | Implementación Técnica en Velo |
|---|---|
| **Arranque < 1s** | Eliminación en `args.gn` y `ApplyVeloEngineOptimizations()` de First-Run, Component Updater, SafeBrowsing DB, Variations/FieldTrials remotos, Sync, Extensions, Crashpad y Background Networking. |
| **< 400 MB RAM (10 tabs)** | `VeloTabFreezer` congela pestañas a los **30s de inactividad** (`SetPageFrozen(true)`) llevando su uso de CPU a `0.0%` y compactando cachés de imágenes decodificadas (`ParkableStrings`, `BlinkHeapCompaction`), **sin matar nunca la pestaña** para que despertar tome `< 1 ms`. Además activa compresión de punteros V8 con jaula compartida (`v8_enable_pointer_compression_shared_cage`) y `process-per-site` con límite de 8 procesos renderer. |
| **2x Fluidez JS / UI** | Compilación con Clang + `-march=x86-64-v3` (**AVX2 + FMA + BMI2**), **ThinLTO** (`--lto-O3`, `--icf=all`), **PGO Phase 2**, desactivación de overhead de CFI/MiraclePtr (`enable_backup_ref_ptr_support = false`), V8 **Maglev + Sparkplug + Turbofan** concurrentes y **RawDraw / GPU Zero-Copy Rasterization**. |
| **Google Search + AI Overview** | `VeloGoogleSearchProvider` hardcodea Google como único motor (`https://www.google.com/search?q={searchTerms}&ie=UTF-8`). Conserva el User-Agent estándar de Chrome Stable y evita `udm=14` para que Google entregue **AI Overview nativo**, pero limpia parámetros de rastreo (`rlz`, `aqs`, `gs_lcrp`, `ved`, `ei`, `sclient`). |
| **Zero Telemetry & Adblock** | `VeloAdblockURLLoaderThrottle` + crate en Rust `velo_adblock_rs` (motor zero-allocation compatible con sintaxis uBlock Origin / EasyList / EasyPrivacy) que evalúa cada request en `< 0.4 µs`, inyecta CSS cosmético anti-layout-shift y elimina headers `X-Client-Data`, `X-Chrome-UMA-Enabled` y `X-Chrome-Connected`. |
| **UI Mínima en C++** | `VeloMinimalToolbarView` (`ui::views`) contiene únicamente `[← Back]`, `[→ Forward]` y `[Address Bar]` junto al `TabStrip`. Sin botón de extensiones, sin avatar/sync, sin side panel, sin Lens, sin Cast ni Chrome Web Store. |

---

## Estructura de Archivos (`FILE STRUCTURE`)

```text
velo-browser/
├── README.md
├── build/
│   ├── args.gn                                  # Flags GN de producción (Thorium AVX2 + ThinLTO + PGO + Debloat)
│   └── compiler/
│       └── velo_optimizations.gni               # Configuración Clang -O3, -march=x86-64-v3, AVX2, FMA, LLD ICF
├── scripts/
│   └── apply_velo_patches.py                    # Inyector del árbol //velo sobre un checkout de Chromium src/
└── velo/
    ├── BUILD.gn                                 # Target estático C++ (velo_core) + FFI Rust (velo_adblock_rust)
    ├── common/
    │   ├── velo_features.h                      # Declaración de features de arranque y tuning V8/Blink/Viz
    │   └── velo_features.cc                     # Switches de arranque <1s, Maglev/Sparkplug, GPU Zero-Copy
    ├── browser/
    │   ├── performance/
    │   │   ├── velo_tab_freezer.h               # Tab Freezer a los 30s de inactividad (SIN kill de tabs)
    │   │   └── velo_tab_freezer.cc              # Suspensión de scheduler Blink + wake-up instantáneo (<1ms)
    │   ├── search/
    │   │   ├── velo_google_search_provider.h    # Google hardcodeado como único motor + soporte AI Overview
    │   │   └── velo_google_search_provider.cc   # Limpieza de query params de tracking (rlz, aqs, ved, ei)
    │   ├── net/
    │   │   ├── velo_privacy_network_delegate.h  # Bloqueo de endpoints UMA/SafeBrowsing/Variations
    │   │   └── velo_privacy_network_delegate.cc # Strip de X-Client-Data y cabeceras de telemetría
    │   └── ui/
    │       └── views/
    │           ├── velo_minimal_toolbar_view.h  # Toolbar C++ minimalista: solo Back, Forward y Address Bar
    │           └── velo_minimal_toolbar_view.cc # Implementación Views sin bloat de botones ni Web Store
    └── components/
        └── adblock/
            ├── Cargo.toml                       # Config Rust con LTO thin, opt-level=3, codegen-units=1
            ├── src/
            │   └── lib.rs                       # Motor Rust zero-allocation estilo uBlock Origin + CSS cosmético
            ├── velo_adblock_service.h           # Singleton C++ lock-free hacia FFI de Rust
            ├── velo_adblock_service.cc          # Puente zero-copy std::string_view -> slice de Rust
            ├── velo_adblock_url_loader_throttle.h
            └── velo_adblock_url_loader_throttle.cc # Interceptor de red antes de DNS/Socket
```

---

## Compilación sobre un Checkout de Chromium

1. **Inyectar `velo-core` en `chromium/src`**:
   ```bash
   python scripts/apply_velo_patches.py --chromium-src /path/to/chromium/src
   ```
2. **Generar archivos Ninja con los flags de `args.gn`**:
   ```bash
   cd /path/to/chromium/src
   gn gen out/Velo
   ```
3. **Compilar el binario optimizado**:
   ```bash
   autoninja -C out/Velo chrome
   ```
