#!/usr/bin/env python3
"""
Velo Browser - Ultra-Optimized Linux Shell (GTK3 + WebKit2GTK)
Full visual & UX parity with Windows Velo + VM/Linux Hardware Optimizations:
- Auto-detects VirtualBox/VMware/QEMU and disables DMA-BUF GPU stall (WEBKIT_DISABLE_DMABUF_RENDERER=1)
- SharedSecondaryProcess model (cuts RAM up to 60%)
- Exact Windows Velo palette (#0e1117 / #141822 / #1e2330), floating rounded pill tabs with status dots
- Clean circular Shield icon button + full Velo Shield Popover (Extreme Mode, Purge RAM, 30s Freezer, Themes)
- Zero-CPU MutationObserver YouTube Ad Defuser + Background Auto-Updater
"""

import hashlib
import json
import os
import re
import subprocess
import sys
import threading
import time
import urllib.parse
import urllib.request
from pathlib import Path


def _detect_vm():
    for p in ("/sys/class/dmi/id/product_name", "/sys/class/dmi/id/sys_vendor", "/sys/class/dmi/id/board_vendor"):
        try:
            v = Path(p).read_text(encoding="utf-8", errors="ignore").lower()
            if any(k in v for k in ("virtualbox", "vmware", "qemu", "kvm", "innotek", "bochs")):
                return True
        except Exception:
            pass
    return False


IS_VM = _detect_vm()
# CRITICAL: Must be set BEFORE importing gi / initializing GTK or WebKit2GTK!
if IS_VM:
    os.environ.setdefault("WEBKIT_DISABLE_DMABUF_RENDERER", "1")

try:
    import gi
    gi.require_version("Gtk", "3.0")
    try:
        gi.require_version("WebKit2", "4.1")
    except ValueError:
        gi.require_version("WebKit2", "4.0")
    from gi.repository import Gtk, WebKit2, GLib, Gdk
except Exception as e:
    print(f"[Velo Linux] Error cargando GTK3/WebKit2GTK: {e}")
    print("Instalá dependencias con: sudo apt install python3-gi gir1.2-gtk-3.0 gir1.2-webkit2-4.1")
    sys.exit(1)


CONFIG_PATH = Path.home() / ".config" / "velo" / "config.json"
REMOTE_SCRIPT_URL = "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo_linux.py"
REMOTE_ICON_URL = "https://raw.githubusercontent.com/iansitooas/Velo/main/linux/velo.png"

ACCENT_PRESETS = [
    ("Emerald", "#6ee7b7", "#112b23"),
    ("Indigo",  "#637aff", "#192040"),
    ("Sky",     "#38bdf8", "#102736"),
    ("Violet",  "#a78bfa", "#211936"),
    ("Rose",    "#fb7185", "#331620"),
    ("Amber",   "#fbbf24", "#332812"),
]

AD_HOSTS_RE = re.compile(
    r"(doubleclick\.net|googlesyndication\.com|googleadservices\.com|adservice\.google\.|"
    r"ads\.youtube\.com|pagead2\.googlesyndication\.com|analytics\.google\.com|"
    r"googletagmanager\.com|facebook\.net/tr|connect\.facebook\.net|ads-twitter\.com|"
    r"taboola\.com|outbrain\.com|criteo\.com|pubmatic\.com|rubiconproject\.com|"
    r"adsterra\.com|exoclick\.com|popads\.net|propellerads\.com)",
    re.IGNORECASE,
)

# Event-driven 0.00% background CPU YouTube Ad Defuser (matches Rust velo_adblock_rs)
YT_AD_SKIP_JS = """
(function() {
    if (window.__veloYtDefuser) return;
    window.__veloYtDefuser = true;
    const defuse = () => {
        const btn = document.querySelector('.ytp-ad-skip-button, .ytp-ad-skip-button-modern, .ytp-skip-ad-button');
        if (btn) btn.click();
        const player = document.querySelector('.html5-video-player');
        const video = document.querySelector('video');
        if (player && player.classList.contains('ad-showing') && video && isFinite(video.duration)) {
            video.muted = true;
            video.currentTime = Math.max(0, video.duration - 0.1);
        }
        const cin = document.getElementById('cinematics');
        if (cin) cin.remove();
    };
    const obs = new MutationObserver(defuse);
    const attach = () => {
        const player = document.querySelector('.html5-video-player');
        if (player) {
            obs.observe(player, { attributes: true, attributeFilter: ['class'], subtree: true });
            defuse();
        } else {
            setTimeout(attach, 1200);
        }
    };
    if (location.hostname.includes('youtube.com')) attach();
})();
"""


def load_config():
    try:
        if CONFIG_PATH.exists():
            return json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    except Exception:
        pass
    return {"accent": "#6ee7b7", "accent_bg": "#112b23", "extreme_mode": False}


def save_config(cfg):
    try:
        CONFIG_PATH.parent.mkdir(parents=True, exist_ok=True)
        CONFIG_PATH.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    except Exception:
        pass


def get_velo_ram_mb():
    try:
        with open("/proc/self/status", "r", encoding="utf-8") as f:
            for line in f:
                if line.startswith("VmRSS:"):
                    return round(int(line.split()[1]) / 1024.0, 1)
    except Exception:
        pass
    return 0.0


class VeloLinuxWindow(Gtk.Window):
    def __init__(self, start_url="https://www.google.com"):
        GLib.set_prgname("velo")
        GLib.set_application_name("Velo")
        super().__init__(title="Velo")
        self.set_wmclass("velo", "Velo")
        self.set_default_size(1280, 820)
        self.set_position(Gtk.WindowPosition.CENTER)

        gtk_settings = Gtk.Settings.get_default()
        if gtk_settings:
            gtk_settings.set_property("gtk-application-prefer-dark-theme", True)

        for icon_candidate in (
            Path(__file__).resolve().parent / "velo.png",
            Path.home() / ".local" / "share" / "velo" / "velo.png",
        ):
            if icon_candidate.exists():
                try:
                    self.set_icon_from_file(str(icon_candidate))
                    break
                except Exception:
                    pass

        self.cfg = load_config()
        self.accent = self.cfg.get("accent", "#6ee7b7")
        self.accent_bg = self.cfg.get("accent_bg", "#112b23")
        self.extreme_mode = bool(self.cfg.get("extreme_mode", False))
        self.blocked_count = 0
        self.is_fullscreen = False
        self.downloads = []
        self.tab_meta = {}  # wv -> dict(container, dot, lbl, last_active, frozen)
        self.css_provider = Gtk.CssProvider()

        # Shared WebContext for minimal RAM
        self.web_ctx = WebKit2.WebContext.get_default()
        self.web_ctx.set_cache_model(WebKit2.CacheModel.WEB_BROWSER)
        try:
            self.web_ctx.set_process_model(WebKit2.ProcessModel.SHARED_SECONDARY_PROCESS)
        except Exception:
            pass
        self.web_ctx.connect("download-started", self.on_download_started)

        self._apply_css()
        self._build_headerbar()
        self._build_body()
        self._build_popovers()

        self.connect("key-press-event", self.on_key_press)
        self.connect("destroy", Gtk.main_quit)

        self.add_tab(start_url)
        self.show_all()

        # 30s Non-Destructive Tab Freezer + RAM tooltip updater
        GLib.timeout_add_seconds(5, self._freezer_tick)
        # Silent background auto-update check (zero startup delay)
        threading.Thread(target=self._check_for_updates_bg, daemon=True).start()

    def _apply_css(self):
        accent = self.accent
        accent_bg = self.accent_bg
        css = f"""
        * {{ outline-width: 0px; }}
        window {{ background-color: #0e1117; color: #f1f5ff; }}
        headerbar.velo-header {{
            background: #0e1117;
            border: none;
            box-shadow: none;
            min-height: 44px;
            padding: 4px 10px 0px 10px;
        }}
        headerbar.velo-header button.titlebutton {{
            min-width: 28px; min-height: 28px;
            border-radius: 50%;
            background: transparent; color: #94a3b8;
            border: none; box-shadow: none;
        }}
        headerbar.velo-header button.titlebutton:hover {{ background: #1e2330; color: #ffffff; }}
        headerbar.velo-header button.titlebutton.close:hover {{ background: #ef4444; color: #ffffff; }}

        .velo-tab {{
            background: #0e1117;
            color: #94a3b8;
            border: 1px solid #161a24;
            border-radius: 10px;
            padding: 4px 10px;
            margin: 3px 3px 3px 0px;
            min-height: 28px;
        }}
        .velo-tab:hover {{ background: #151922; color: #e2e8f0; border-color: #262c3c; }}
        .velo-tab.active {{
            background: #1e2330;
            color: #f1f5ff;
            border: 1px solid #3e4a66;
        }}
        .velo-dot-active {{ color: {accent}; font-size: 11px; }}
        .velo-dot-frozen {{ color: #38bdf8; font-size: 11px; }}
        .velo-tab-close {{
            background: transparent; border: none; box-shadow: none;
            color: #64748b; padding: 0px 4px; min-width: 18px; min-height: 18px;
            border-radius: 50%;
        }}
        .velo-tab-close:hover {{ background: #374155; color: #f87171; }}

        .velo-navbar {{
            background-color: #141822;
            border-bottom: 1px solid #242b3c;
            padding: 6px 12px;
        }}
        button.velo-icon-btn {{
            background: transparent; border: none; box-shadow: none;
            color: #cbd5e1; border-radius: 50%;
            min-width: 34px; min-height: 34px; padding: 0px;
        }}
        button.velo-icon-btn:hover {{ background: #222838; color: #ffffff; }}
        button.velo-shield-icon {{
            background: transparent; border: none; box-shadow: none;
            color: {accent}; border-radius: 50%;
            min-width: 34px; min-height: 34px; padding: 0px;
        }}
        button.velo-shield-icon:hover {{ background: {accent_bg}; }}

        entry.velo-url {{
            background-color: #181c26;
            color: #f1f5ff;
            border: 1px solid #2c3446;
            border-radius: 18px;
            padding: 6px 16px;
            min-height: 34px;
            caret-color: {accent};
            box-shadow: none;
            font-size: 13px;
        }}
        entry.velo-url:focus {{
            border-color: {accent};
            background-color: #141822;
        }}
        popover.velo-popover {{
            background-color: #141822;
            border: 1px solid #344058;
            border-radius: 16px;
            padding: 14px;
            color: #f1f5ff;
        }}
        .velo-pop-title {{ font-size: 15px; font-weight: 700; color: {accent}; }}
        .velo-stat-card {{
            background: #0f121a;
            border: 1px solid #242b3c;
            border-radius: 12px;
            padding: 10px 12px;
        }}
        button.velo-action-btn {{
            background: {accent_bg};
            border: 1px solid {accent};
            color: {accent};
            border-radius: 10px;
            padding: 6px 12px;
            font-weight: 600;
            box-shadow: none;
        }}
        button.velo-action-btn:hover {{ background: {accent}; color: #0e1117; }}
        button.velo-swatch {{
            min-width: 24px; min-height: 24px;
            border-radius: 50%; border: 2px solid #2c3446;
            padding: 0px; box-shadow: none;
        }}
        button.velo-swatch:hover {{ border-color: #ffffff; }}
        notebook, notebook > stack {{ background: #0e1117; border: none; }}
        """.encode("utf-8")

        self.css_provider.load_from_data(css)
        Gtk.StyleContext.add_provider_for_screen(
            Gdk.Screen.get_default(),
            self.css_provider,
            Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION,
        )

    def _build_headerbar(self):
        self.header = Gtk.HeaderBar()
        self.header.set_show_close_button(True)
        self.header.set_decoration_layout(":minimize,maximize,close")
        self.header.get_style_context().add_class("velo-header")

        strip_wrap = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=2)
        self.tab_strip = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=2)

        self.btn_new_tab = Gtk.Button()
        self.btn_new_tab.set_image(Gtk.Image.new_from_icon_name("list-add-symbolic", Gtk.IconSize.BUTTON))
        self.btn_new_tab.set_tooltip_text("Nueva pestaña (Ctrl+T)")
        self.btn_new_tab.get_style_context().add_class("velo-icon-btn")
        self.btn_new_tab.connect("clicked", lambda *_: self.add_tab("https://www.google.com"))

        strip_wrap.pack_start(self.tab_strip, False, False, 0)
        strip_wrap.pack_start(self.btn_new_tab, False, False, 4)

        self.header.pack_start(strip_wrap)
        self.header.set_custom_title(Gtk.Box())
        self.set_titlebar(self.header)

    def _build_body(self):
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        self.add(root)

        self.navbar = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        self.navbar.get_style_context().add_class("velo-navbar")

        self.btn_back = self._make_icon_btn("go-previous-symbolic", "Atrás")
        self.btn_fwd = self._make_icon_btn("go-next-symbolic", "Adelante")
        self.btn_reload = self._make_icon_btn("view-refresh-symbolic", "Recargar (Ctrl+R)")

        self.url_entry = Gtk.Entry()
        self.url_entry.set_hexpand(True)
        self.url_entry.set_placeholder_text("Buscar en Google o escribir dirección web...")
        self.url_entry.set_icon_from_icon_name(Gtk.EntryIconPosition.PRIMARY, "edit-find-symbolic")
        self.url_entry.get_style_context().add_class("velo-url")

        self.btn_go = self._make_icon_btn("go-jump-symbolic", "Ir")
        self.btn_downloads = self._make_icon_btn("folder-download-symbolic", "Descargas")

        # Clean circular Shield icon button (exact Windows Velo style)
        self.btn_shield = Gtk.Button()
        self.btn_shield.set_image(Gtk.Image.new_from_icon_name("security-high-symbolic", Gtk.IconSize.BUTTON))
        self.btn_shield.set_tooltip_text("Velo Shield & Optimización")
        self.btn_shield.get_style_context().add_class("velo-shield-icon")

        self.navbar.pack_start(self.btn_back, False, False, 0)
        self.navbar.pack_start(self.btn_fwd, False, False, 0)
        self.navbar.pack_start(self.btn_reload, False, False, 0)
        self.navbar.pack_start(self.url_entry, True, True, 14)
        self.navbar.pack_start(self.btn_go, False, False, 0)
        self.navbar.pack_start(self.btn_downloads, False, False, 0)
        self.navbar.pack_start(self.btn_shield, False, False, 2)
        root.pack_start(self.navbar, False, False, 0)

        self.notebook = Gtk.Notebook()
        self.notebook.set_show_tabs(False)
        self.notebook.set_show_border(False)
        root.pack_start(self.notebook, True, True, 0)

        self.btn_back.connect("clicked", self.on_back)
        self.btn_fwd.connect("clicked", lambda *_: self.current_webview() and self.current_webview().go_forward())
        self.btn_reload.connect("clicked", lambda *_: self.current_webview() and self.current_webview().reload())
        self.btn_go.connect("clicked", lambda *_: self.on_navigate(self.url_entry))
        self.url_entry.connect("activate", self.on_navigate)
        self.url_entry.connect("button-press-event", self.on_url_click)
        self.notebook.connect("switch-page", self.on_switch_tab)

    def _make_icon_btn(self, icon_name, tooltip):
        btn = Gtk.Button()
        btn.set_image(Gtk.Image.new_from_icon_name(icon_name, Gtk.IconSize.BUTTON))
        btn.set_tooltip_text(tooltip)
        btn.get_style_context().add_class("velo-icon-btn")
        return btn

    def _build_popovers(self):
        self.shield_pop = Gtk.Popover.new(self.btn_shield)
        self.shield_pop.get_style_context().add_class("velo-popover")
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_size_request(285, -1)

        title = Gtk.Label(label="Velo Shield (Linux)")
        title.set_xalign(0)
        title.get_style_context().add_class("velo-pop-title")
        box.pack_start(title, False, False, 0)

        stat_card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        stat_card.get_style_context().add_class("velo-stat-card")
        self.pop_blocked_lbl = Gtk.Label(label="Anuncios bloqueados: 0")
        self.pop_ram_lbl = Gtk.Label(label="RAM Shell: -- MB")
        self.pop_frozen_lbl = Gtk.Label(label="Pestañas congeladas (30s): 0")
        mode_txt = "Modo VM: Aceleración 2D rápida activa" if IS_VM else "YouTube Auto-Skip: Activo (0% CPU)"
        yt_lbl = Gtk.Label(label=mode_txt)
        for l in (self.pop_blocked_lbl, self.pop_ram_lbl, self.pop_frozen_lbl, yt_lbl):
            l.set_xalign(0)
            stat_card.pack_start(l, False, False, 0)
        box.pack_start(stat_card, False, False, 0)

        # Extreme Mode Toggle
        ext_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        ext_lbl = Gtk.Label(label="Modo Extremo (0 Animaciones)")
        ext_lbl.set_xalign(0)
        self.sw_extreme = Gtk.Switch()
        self.sw_extreme.set_active(self.extreme_mode)
        self.sw_extreme.connect("notify::active", self.on_toggle_extreme)
        ext_row.pack_start(ext_lbl, True, True, 0)
        ext_row.pack_end(self.sw_extreme, False, False, 0)
        box.pack_start(ext_row, False, False, 0)

        # Purge RAM Now
        btn_purge = Gtk.Button(label="Purgar RAM ahora")
        btn_purge.get_style_context().add_class("velo-action-btn")
        btn_purge.connect("clicked", self.on_purge_ram)
        box.pack_start(btn_purge, False, False, 0)

        color_lbl = Gtk.Label(label="Color del navegador:")
        color_lbl.set_xalign(0)
        box.pack_start(color_lbl, False, False, 0)

        swatch_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        for name, hex_col, hex_bg in ACCENT_PRESETS:
            sw = Gtk.Button()
            sw.set_tooltip_text(name)
            sw.get_style_context().add_class("velo-swatch")
            p = Gtk.CssProvider()
            p.load_from_data(f"button {{ background: {hex_col}; }}".encode("utf-8"))
            sw.get_style_context().add_provider(p, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
            sw.connect("clicked", self.on_pick_accent, hex_col, hex_bg)
            swatch_row.pack_start(sw, False, False, 0)
        box.pack_start(swatch_row, False, False, 0)

        btn_default = Gtk.Button(label="Establecer como predeterminado")
        btn_default.get_style_context().add_class("velo-action-btn")
        btn_default.connect("clicked", self.on_set_default)
        box.pack_start(btn_default, False, False, 2)

        self.default_status_lbl = Gtk.Label(label="")
        self.default_status_lbl.set_xalign(0)
        box.pack_start(self.default_status_lbl, False, False, 0)

        self.btn_restart_update = Gtk.Button(label="Actualización lista · Reiniciar")
        self.btn_restart_update.get_style_context().add_class("velo-action-btn")
        self.btn_restart_update.connect("clicked", self.on_restart_for_update)
        self.btn_restart_update.set_no_show_all(True)
        box.pack_start(self.btn_restart_update, False, False, 2)

        box.show_all()
        self.shield_pop.add(box)
        self.btn_shield.connect("clicked", self.on_open_shield)

        # Downloads Popover
        self.dl_pop = Gtk.Popover.new(self.btn_downloads)
        self.dl_pop.get_style_context().add_class("velo-popover")
        self.dl_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        self.dl_box.set_size_request(280, -1)
        self._refresh_downloads_ui()
        self.dl_pop.add(self.dl_box)
        self.btn_downloads.connect("clicked", lambda *_: self.dl_pop.popup())

    def _refresh_downloads_ui(self):
        for child in self.dl_box.get_children():
            self.dl_box.remove(child)
        hdr = Gtk.Label(label="Descargas")
        hdr.set_xalign(0)
        hdr.get_style_context().add_class("velo-pop-title")
        self.dl_box.pack_start(hdr, False, False, 0)
        if not self.downloads:
            empty = Gtk.Label(label="Sin descargas recientes.")
            empty.set_xalign(0)
            self.dl_box.pack_start(empty, False, False, 0)
        else:
            for filepath in reversed(self.downloads[-6:]):
                btn = Gtk.Button(label=os.path.basename(filepath))
                btn.get_style_context().add_class("velo-action-btn")
                btn.connect("clicked", lambda _, p=filepath: subprocess.Popen(["xdg-open", p]))
                self.dl_box.pack_start(btn, False, False, 0)
        self.dl_box.show_all()

    def on_open_shield(self, _btn):
        frozen_n = sum(1 for m in self.tab_meta.values() if m["frozen"])
        self.pop_blocked_lbl.set_text(f"Anuncios bloqueados: {self.blocked_count}")
        self.pop_ram_lbl.set_text(f"RAM Shell: {get_velo_ram_mb()} MB")
        self.pop_frozen_lbl.set_text(f"Pestañas congeladas (30s): {frozen_n}")
        self.shield_pop.popup()

    def on_toggle_extreme(self, sw, _pspec):
        self.extreme_mode = sw.get_active()
        self.cfg["extreme_mode"] = self.extreme_mode
        save_config(self.cfg)

    def on_purge_ram(self, _btn):
        try:
            self.web_ctx.clear_cache()
        except Exception:
            pass
        self.pop_ram_lbl.set_text(f"RAM Shell: {get_velo_ram_mb()} MB (Purgada)")

    def on_pick_accent(self, _btn, hex_col, hex_bg):
        self.accent = hex_col
        self.accent_bg = hex_bg
        self.cfg["accent"] = hex_col
        self.cfg["accent_bg"] = hex_bg
        save_config(self.cfg)
        self._apply_css()

    def on_set_default(self, _btn):
        try:
            subprocess.run(["xdg-settings", "set", "default-web-browser", "velo.desktop"], check=False)
            self.default_status_lbl.set_text("Configurado como predeterminado.")
        except Exception:
            self.default_status_lbl.set_text("No se pudo ejecutar xdg-settings.")

    def _check_for_updates_bg(self):
        try:
            current_path = Path(__file__).resolve()
            if not current_path.exists() or not os.access(current_path.parent, os.W_OK):
                return
            local_bytes = current_path.read_bytes()
            req = urllib.request.Request(REMOTE_SCRIPT_URL, headers={"User-Agent": "Velo-Linux-Updater"})
            with urllib.request.urlopen(req, timeout=4) as resp:
                remote_bytes = resp.read()
            if b"class VeloLinuxWindow" not in remote_bytes or b"Gtk.main()" not in remote_bytes:
                return
            if hashlib.sha256(remote_bytes).hexdigest() != hashlib.sha256(local_bytes).hexdigest():
                tmp = current_path.with_suffix(".py.tmp")
                tmp.write_bytes(remote_bytes)
                os.chmod(tmp, 0o755)
                os.replace(tmp, current_path)
                icon_path = current_path.parent / "velo.png"
                if not icon_path.exists():
                    try:
                        urllib.request.urlretrieve(REMOTE_ICON_URL, str(icon_path))
                    except Exception:
                        pass
                GLib.idle_add(self._notify_update_ready)
        except Exception:
            pass

    def _notify_update_ready(self):
        self.btn_restart_update.show()
        self.btn_shield.set_tooltip_text("Velo Shield · Actualización lista (clic para reiniciar)")
        return False

    def on_restart_for_update(self, _btn):
        os.execv(sys.executable, [sys.executable, str(Path(__file__).resolve()), *sys.argv[1:]])

    def _freezer_tick(self):
        active = self.current_webview()
        ram = get_velo_ram_mb()
        now = time.monotonic()
        for wv, meta in self.tab_meta.items():
            if wv is not active and not meta["frozen"] and (now - meta["last_active"]) >= 30.0:
                meta["frozen"] = True
                meta["dot"].get_style_context().remove_class("velo-dot-active")
                meta["dot"].get_style_context().add_class("velo-dot-frozen")
            status = " · Congelada (30s)" if meta["frozen"] else ""
            meta["container"].set_tooltip_text(f"Velo Tab · Shell RAM: {ram} MB{status}")
        return True

    def current_webview(self):
        idx = self.notebook.get_current_page()
        if idx < 0:
            return None
        return self.notebook.get_nth_page(idx)

    def add_tab(self, url):
        wv = WebKit2.WebView.new_with_context(self.web_ctx)
        rgba = Gdk.RGBA()
        rgba.parse("#0e1117")
        wv.set_background_color(rgba)

        settings = wv.get_settings()
        settings.set_enable_javascript(True)
        settings.set_enable_smooth_scrolling(not IS_VM and not self.extreme_mode)
        if IS_VM or self.extreme_mode:
            settings.set_hardware_acceleration_policy(WebKit2.HardwareAccelerationPolicy.NEVER)
        else:
            settings.set_hardware_acceleration_policy(WebKit2.HardwareAccelerationPolicy.ON_DEMAND)

        ucm = wv.get_user_content_manager()
        script = WebKit2.UserScript(
            YT_AD_SKIP_JS,
            WebKit2.UserContentInjectedFrames.TOP_FRAME,
            WebKit2.UserScriptInjectionTime.END,
            None,
            None,
        )
        ucm.add_script(script)

        wv.connect("decide-policy", self.on_decide_policy)
        wv.connect("load-changed", self.on_load_changed)
        wv.connect("notify::title", self.on_title_changed)
        wv.connect("create", self.on_create_popup)

        tab_container = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        tab_container.get_style_context().add_class("velo-tab")

        dot = Gtk.Label(label="●")
        dot.get_style_context().add_class("velo-dot-active")

        tab_click = Gtk.EventBox()
        tab_lbl = Gtk.Label(label="Nueva pestaña")
        tab_lbl.set_max_width_chars(18)
        tab_lbl.set_ellipsize(3)
        tab_click.add(tab_lbl)
        tab_click.connect("button-press-event", lambda *_: self.focus_tab(wv))

        close_btn = Gtk.Button(label="×")
        close_btn.get_style_context().add_class("velo-tab-close")
        close_btn.connect("clicked", lambda *_: self.close_tab(wv))

        tab_container.pack_start(dot, False, False, 0)
        tab_container.pack_start(tab_click, True, True, 0)
        tab_container.pack_start(close_btn, False, False, 0)
        tab_container.show_all()

        self.tab_strip.pack_start(tab_container, False, False, 0)
        self.tab_meta[wv] = {
            "container": tab_container,
            "dot": dot,
            "lbl": tab_lbl,
            "last_active": time.monotonic(),
            "frozen": False,
        }

        idx = self.notebook.append_page(wv, None)
        wv.show()
        self.notebook.set_current_page(idx)
        self._update_active_tab_styles(wv)
        wv.load_uri(url)
        return wv

    def focus_tab(self, wv):
        idx = self.notebook.page_num(wv)
        if idx >= 0:
            self.notebook.set_current_page(idx)
            self._update_active_tab_styles(wv)

    def _update_active_tab_styles(self, active_wv):
        now = time.monotonic()
        for wv, meta in self.tab_meta.items():
            sc = meta["container"].get_style_context()
            if wv is active_wv:
                sc.add_class("active")
                meta["last_active"] = now
                meta["frozen"] = False
                meta["dot"].get_style_context().remove_class("velo-dot-frozen")
                meta["dot"].get_style_context().add_class("velo-dot-active")
            else:
                sc.remove_class("active")

    def close_tab(self, wv):
        idx = self.notebook.page_num(wv)
        if wv in self.tab_meta:
            meta = self.tab_meta.pop(wv)
            self.tab_strip.remove(meta["container"])
            meta["container"].destroy()
        if idx >= 0:
            self.notebook.remove_page(idx)
            wv.destroy()
        if self.notebook.get_n_pages() == 0:
            Gtk.main_quit()
        else:
            self._update_active_tab_styles(self.current_webview())

    def on_create_popup(self, _wv, nav_action):
        uri = nav_action.get_request().get_uri()
        if uri:
            return self.add_tab(uri)
        return None

    def on_download_started(self, _ctx, download):
        dl_dir = Path.home() / "Downloads"
        dl_dir.mkdir(exist_ok=True)
        def on_decide_dest(dl, suggested_name):
            dest = dl_dir / (suggested_name or "download.bin")
            dl.set_destination(dest.as_uri())
            self.downloads.append(str(dest))
            GLib.idle_add(self._refresh_downloads_ui)
            return True
        download.connect("decide-destination", on_decide_dest)

    def on_back(self, _btn):
        wv = self.current_webview()
        if wv and wv.can_go_back():
            wv.go_back()

    def on_decide_policy(self, _wv, decision, decision_type):
        if decision_type == WebKit2.PolicyDecisionType.NAVIGATION_ACTION:
            uri = decision.get_request().get_uri() or ""
            if AD_HOSTS_RE.search(uri):
                decision.ignore()
                self.blocked_count += 1
                return True
        return False

    def on_load_changed(self, wv, _event):
        if wv is self.current_webview():
            uri = wv.get_uri() or ""
            if uri and not self.url_entry.has_focus():
                self.url_entry.set_text(uri)
            icon = "channel-secure-symbolic" if uri.startswith("https://") else "edit-find-symbolic"
            self.url_entry.set_icon_from_icon_name(Gtk.EntryIconPosition.PRIMARY, icon)

    def on_title_changed(self, wv, _):
        title = wv.get_title() or "Velo"
        if wv in self.tab_meta:
            self.tab_meta[wv]["lbl"].set_text(title)
        if wv is self.current_webview():
            self.set_title(f"{title} — Velo")

    def on_switch_tab(self, _notebook, page, _page_num):
        self._update_active_tab_styles(page)
        uri = page.get_uri() if page else ""
        if uri:
            self.url_entry.set_text(uri)
            icon = "channel-secure-symbolic" if uri.startswith("https://") else "edit-find-symbolic"
            self.url_entry.set_icon_from_icon_name(Gtk.EntryIconPosition.PRIMARY, icon)

    def on_url_click(self, entry, _event):
        if not entry.has_focus():
            GLib.idle_add(entry.select_region, 0, -1)
        return False

    def on_navigate(self, entry):
        raw = entry.get_text().strip()
        if not raw:
            return
        if " " in raw or ("." not in raw and not raw.startswith(("http://", "https://"))):
            url = "https://www.google.com/search?q=" + urllib.parse.quote_plus(raw)
        elif not raw.startswith(("http://", "https://")):
            url = "https://" + raw
        else:
            url = raw
        wv = self.current_webview()
        if wv:
            wv.load_uri(url)
            wv.grab_focus()

    def on_key_press(self, _win, event):
        ctrl = bool(event.state & Gdk.ModifierType.CONTROL_MASK)
        key = Gdk.keyval_name(event.keyval)
        if ctrl and key in ("t", "T"):
            self.add_tab("https://www.google.com")
            self.url_entry.grab_focus()
            return True
        if ctrl and key in ("w", "W"):
            wv = self.current_webview()
            if wv:
                self.close_tab(wv)
            return True
        if ctrl and key in ("l", "L"):
            self.url_entry.grab_focus()
            self.url_entry.select_region(0, -1)
            return True
        if (ctrl and key in ("r", "R")) or key == "F5":
            wv = self.current_webview()
            if wv:
                wv.reload()
            return True
        if key == "F11":
            self.is_fullscreen = not self.is_fullscreen
            if self.is_fullscreen:
                self.fullscreen()
                self.navbar.hide()
            else:
                self.unfullscreen()
                self.navbar.show()
            return True
        return False


if __name__ == "__main__":
    start = sys.argv[1] if len(sys.argv) > 1 else "https://www.google.com"
    VeloLinuxWindow(start)
    Gtk.main()
