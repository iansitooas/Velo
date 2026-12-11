#!/usr/bin/env bash
set -euo pipefail

echo "=== Instalador de Velo Browser para Linux ==="

INSTALL_DIR="$HOME/.local/share/velo"
BIN_DIR="$HOME/.local/bin"
APP_DIR="$HOME/.local/share/applications"

mkdir -p "$INSTALL_DIR" "$BIN_DIR" "$APP_DIR"

# Instalar dependencias GTK3 + WebKit2GTK si no están presentes
if ! python3 -c "import gi; gi.require_version('Gtk', '3.0')" 2>/dev/null; then
  echo "[*] Instalando dependencias GTK3 / WebKit2GTK..."
  if command -v apt-get >/dev/null 2>&1; then
    sudo apt-get update && sudo apt-get install -y python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.1 || sudo apt-get install -y python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.0
  elif command -v dnf >/dev/null 2>&1; then
    sudo dnf install -y python3-gobject gtk3 webkit2gtk4.1
  elif command -v pacman >/dev/null 2>&1; then
    sudo pacman -S --noconfirm python-gobject gtk3 webkit2gtk-4.1
  else
    echo "[!] Instalá manualmente python3-gi y WebKit2GTK para tu distro."
  fi
fi

echo "[*] Descargando Velo para Linux..."
curl -fsSL "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo_linux.py" -o "$INSTALL_DIR/velo_linux.py"
curl -fsSL "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo.png" -o "$INSTALL_DIR/velo.png"
chmod +x "$INSTALL_DIR/velo_linux.py"

cat > "$BIN_DIR/velo" <<EOF
#!/usr/bin/env bash
exec python3 "$INSTALL_DIR/velo_linux.py" "\$@"
EOF
chmod +x "$BIN_DIR/velo"

cat > "$APP_DIR/velo.desktop" <<EOF
[Desktop Entry]
Name=Velo Browser
Comment=Navegador ultra-optimizado y minimalista
Exec=$BIN_DIR/velo %u
Icon=$INSTALL_DIR/velo.png
Terminal=false
Type=Application
Categories=Network;WebBrowser;
MimeType=text/html;text/xml;application/xhtml+xml;x-scheme-handler/http;x-scheme-handler/https;
EOF

echo "[OK] Velo instalado en $BIN_DIR/velo"
echo "Ejecutá 'velo' para abrirlo (asegurate de tener ~/.local/bin en tu PATH)."
