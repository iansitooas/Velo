#!/usr/bin/env bash
set -euo pipefail

echo "=== Instalador de Velo Browser para Linux (Rust + WebKit2GTK) ==="

INSTALL_DIR="$HOME/.local/share/velo"
BIN_DIR="$HOME/.local/bin"
APP_DIR="$HOME/.local/share/applications"

mkdir -p "$INSTALL_DIR" "$BIN_DIR" "$APP_DIR"

echo "[*] Descargando ícono de Velo..."
curl -fsSL "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo.png" -o "$INSTALL_DIR/velo.png"

ARCH="$(uname -m)"
INSTALLED_RUST=0

# 1. Intentar descargar el binario nativo compilado en Rust desde GitHub Releases (x86_64)
if [ "$ARCH" = "x86_64" ]; then
  echo "[*] Buscando binario nativo en Rust (Velo-linux-x64.tar.gz)..."
  if curl -fsSL "https://github.com/iansitooas/Velo/releases/latest/download/Velo-linux-x64.tar.gz" -o "$INSTALL_DIR/velo-linux.tar.gz" 2>/dev/null; then
    tar -xzf "$INSTALL_DIR/velo-linux.tar.gz" -C "$INSTALL_DIR"
    rm -f "$INSTALL_DIR/velo-linux.tar.gz"
    if [ -x "$INSTALL_DIR/velo" ]; then
      ln -sf "$INSTALL_DIR/velo" "$BIN_DIR/velo"
      INSTALLED_RUST=1
      echo "[OK] Binario nativo en Rust instalado!"
    fi
  fi
fi

# 2. Fallback ligero (ARM64 o si aún no hay binario Rust publicado): velo_linux.py optimizado
if [ "$INSTALLED_RUST" -eq 0 ]; then
  if ! python3 -c "import gi; gi.require_version('Gtk', '3.0')" 2>/dev/null; then
    echo "[*] Instalando dependencias GTK3 / WebKit2GTK..."
    if command -v apt-get >/dev/null 2>&1; then
      sudo apt-get update && sudo apt-get install -y python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.1 || sudo apt-get install -y python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.0
    elif command -v dnf >/dev/null 2>&1; then
      sudo dnf install -y python3-gobject gtk3 webkit2gtk4.1
    elif command -v pacman >/dev/null 2>&1; then
      sudo pacman -S --noconfirm python-gobject gtk3 webkit2gtk-4.1
    fi
  fi

  echo "[*] Descargando Velo Linux (modo Python/GTK3 optimizado)..."
  curl -fsSL "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo_linux.py" -o "$INSTALL_DIR/velo_linux.py"
  chmod +x "$INSTALL_DIR/velo_linux.py"

  cat > "$BIN_DIR/velo" <<EOF
#!/usr/bin/env bash
exec python3 "$INSTALL_DIR/velo_linux.py" "\$@"
EOF
  chmod +x "$BIN_DIR/velo"
fi

cat > "$APP_DIR/velo.desktop" <<EOF
[Desktop Entry]
Name=Velo Browser
Comment=Navegador ultra-optimizado en Rust + WebKit2GTK
Exec=$BIN_DIR/velo %u
Icon=$INSTALL_DIR/velo.png
StartupWMClass=velo
Terminal=false
Type=Application
Categories=Network;WebBrowser;
MimeType=text/html;text/xml;application/xhtml+xml;x-scheme-handler/http;x-scheme-handler/https;
EOF

if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database "$APP_DIR" 2>/dev/null || true
fi

echo "[OK] Velo instalado en $BIN_DIR/velo"
echo "Ejecutá 'velo' para abrirlo."
