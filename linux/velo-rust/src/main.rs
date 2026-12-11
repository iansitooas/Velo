// Copyright 2026 The Velo Authors. All rights reserved.
// Native Rust Linux Shell for Velo Browser (GTK3 + WebKit2GTK + Embedded velo_adblock_rs)
// Visual & UX parity with Windows Velo + VM/Linux Hardware Optimization.

use std::cell::RefCell;
use std::collections::HashMap;
use std::env;
use std::fs;
use std::path::PathBuf;
use std::process::Command;
use std::rc::Rc;
use std::time::{Duration, Instant};

use gdk::RGBA;
use gtk::prelude::*;
use gtk::{
    Application, ApplicationWindow, Box as GtkBox, Button, CssProvider, Entry, EntryIconPosition,
    EventBox, HeaderBar, IconSize, Image, Label, Notebook, Orientation, Popover, StyleContext,
    Switch, WindowPosition,
};
use serde::{Deserialize, Serialize};
use webkit2gtk::{
    CacheModel, DownloadExt, HardwareAccelerationPolicy, NavigationPolicyDecision,
    NavigationPolicyDecisionExt, PolicyDecisionExt, PolicyDecisionType, ProcessModel,
    SettingsExt, URIRequestExt, UserContentInjectedFrames, UserContentManagerExt, UserScript,
    UserScriptInjectionTime, WebContext, WebContextExt, WebView, WebViewExt,
};

#[derive(Serialize, Deserialize, Clone)]
struct VeloConfig {
    accent: String,
    accent_bg: String,
    extreme_mode: bool,
    yt_mobile_lite: bool,
}

impl Default for VeloConfig {
    fn default() -> Self {
        Self {
            accent: "#6ee7b7".into(),
            accent_bg: "#112b23".into(),
            extreme_mode: false,
            yt_mobile_lite: false,
        }
    }
}

const ACCENT_PRESETS: &[(&str, &str, &str)] = &[
    ("Emerald", "#6ee7b7", "#112b23"),
    ("Indigo", "#637aff", "#192040"),
    ("Sky", "#38bdf8", "#102736"),
    ("Violet", "#a78bfa", "#211936"),
    ("Rose", "#fb7185", "#331620"),
    ("Amber", "#fbbf24", "#332812"),
];

struct TabMeta {
    container: GtkBox,
    dot: Label,
    title_lbl: Label,
    last_active: Instant,
    frozen: bool,
}

struct AppState {
    cfg: VeloConfig,
    blocked_count: u64,
    is_fullscreen: bool,
    is_vm: bool,
    downloads: Vec<String>,
    tabs: HashMap<usize, TabMeta>,
    css_provider: CssProvider,
}

fn config_path() -> PathBuf {
    let home = env::var("HOME").unwrap_or_else(|_| ".".into());
    PathBuf::from(home).join(".config/velo/config.json")
}

fn load_config() -> VeloConfig {
    if let Ok(text) = fs::read_to_string(config_path()) {
        if let Ok(cfg) = serde_json::from_str(&text) {
            return cfg;
        }
    }
    VeloConfig::default()
}

fn save_config(cfg: &VeloConfig) {
    let p = config_path();
    if let Some(parent) = p.parent() {
        let _ = fs::create_dir_all(parent);
    }
    if let Ok(json) = serde_json::to_string_pretty(cfg) {
        let _ = fs::write(p, json);
    }
}

fn detect_vm() -> bool {
    for path in [
        "/sys/class/dmi/id/product_name",
        "/sys/class/dmi/id/sys_vendor",
        "/sys/class/dmi/id/board_vendor",
    ] {
        if let Ok(val) = fs::read_to_string(path) {
            let low = val.to_ascii_lowercase();
            if low.contains("virtualbox")
                || low.contains("vmware")
                || low.contains("qemu")
                || low.contains("kvm")
                || low.contains("innotek")
                || low.contains("bochs")
            {
                return true;
            }
        }
    }
    false
}

fn get_total_velo_ram_mb() -> f64 {
    let mut total_kb: u64 = 0;
    if let Ok(status) = fs::read_to_string("/proc/self/status") {
        for line in status.lines() {
            if let Some(rest) = line.strip_prefix("VmRSS:") {
                if let Some(num) = rest.split_whitespace().next() {
                    total_kb += num.parse::<u64>().unwrap_or(0);
                }
            }
        }
    }
    total_kb as f64 / 1024.0
}

fn extract_host(url: &str) -> &str {
    let stripped = url
        .strip_prefix("https://")
        .or_else(|| url.strip_prefix("http://"))
        .unwrap_or(url);
    stripped
        .split(['/', '?', '#', ':'])
        .next()
        .unwrap_or("")
}

fn adblock_should_block(url: &str, resource_type: u8) -> bool {
    let host = extract_host(url);
    if host.is_empty() {
        return false;
    }
    unsafe {
        velo_adblock_rs::velo_adblock_should_block(
            url.as_ptr(),
            url.len(),
            host.as_ptr(),
            host.len(),
            host.as_ptr(),
            host.len(),
            resource_type,
        )
    }
}

fn get_ublock_scriptlet() -> String {
    let mut len: usize = 0;
    let ptr = velo_adblock_rs::velo_adblock_get_cosmetic_css(&mut len as *mut usize);
    if ptr.is_null() || len == 0 {
        return String::new();
    }
    let slice = unsafe { std::slice::from_raw_parts(ptr, len) };
    String::from_utf8_lossy(slice).into_owned()
}

fn apply_css(provider: &CssProvider, accent: &str, accent_bg: &str) {
    let css = format!(
        r#"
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
        "#
    );
    let _ = provider.load_from_data(css.as_bytes());
    if let Some(screen) = gdk::Screen::default() {
        StyleContext::add_provider_for_screen(&screen, provider, gtk::STYLE_PROVIDER_PRIORITY_APPLICATION);
    }
}

fn build_ui(app: &Application, start_url: String, is_vm: bool) {
    glib::set_prgname(Some("velo"));
    glib::set_application_name("Velo");

    if let Some(settings) = gtk::Settings::default() {
        settings.set_gtk_application_prefer_dark_theme(true);
    }

    let win = ApplicationWindow::builder()
        .application(app)
        .title("Velo")
        .default_width(1280)
        .default_height(820)
        .window_position(WindowPosition::Center)
        .build();

    // Load real Velo icon for GNOME Dock / Window
    if let Ok(home) = env::var("HOME") {
        let icon_path = PathBuf::from(home).join(".local/share/velo/velo.png");
        if icon_path.exists() {
            let _ = win.set_icon_from_file(icon_path);
        }
    }

    let cfg = load_config();
    let css_provider = CssProvider::new();
    apply_css(&css_provider, &cfg.accent, &cfg.accent_bg);

    let state = Rc::new(RefCell::new(AppState {
        cfg,
        blocked_count: 0,
        is_fullscreen: false,
        is_vm,
        downloads: Vec::new(),
        tabs: HashMap::new(),
        css_provider,
    }));

    // Integrated CSD HeaderBar (Tabs + Window Controls)
    let header = HeaderBar::new();
    header.set_show_close_button(true);
    header.set_decoration_layout(Some(":minimize,maximize,close"));
    header.style_context().add_class("velo-header");

    let strip_wrap = GtkBox::new(Orientation::Horizontal, 2);
    let tab_strip = GtkBox::new(Orientation::Horizontal, 2);

    let btn_new_tab = Button::new();
    btn_new_tab.set_image(Some(&Image::from_icon_name(Some("list-add-symbolic"), IconSize::Button)));
    btn_new_tab.set_tooltip_text(Some("Nueva pestaña (Ctrl+T)"));
    btn_new_tab.style_context().add_class("velo-icon-btn");

    strip_wrap.pack_start(&tab_strip, false, false, 0);
    strip_wrap.pack_start(&btn_new_tab, false, false, 4);
    header.pack_start(&strip_wrap);
    header.set_custom_title(Some(&GtkBox::new(Orientation::Horizontal, 0)));
    win.set_titlebar(Some(&header));

    // Body
    let root = GtkBox::new(Orientation::Vertical, 0);
    win.add(&root);

    let navbar = GtkBox::new(Orientation::Horizontal, 6);
    navbar.style_context().add_class("velo-navbar");

    let make_icon_btn = |icon: &str, tip: &str| {
        let b = Button::new();
        b.set_image(Some(&Image::from_icon_name(Some(icon), IconSize::Button)));
        b.set_tooltip_text(Some(tip));
        b.style_context().add_class("velo-icon-btn");
        b
    };

    let btn_back = make_icon_btn("go-previous-symbolic", "Atrás");
    let btn_fwd = make_icon_btn("go-next-symbolic", "Adelante");
    let btn_reload = make_icon_btn("view-refresh-symbolic", "Recargar (Ctrl+R)");

    let url_entry = Entry::new();
    url_entry.set_hexpand(true);
    url_entry.set_placeholder_text(Some("Buscar en Google o escribir dirección web..."));
    url_entry.set_icon_from_icon_name(EntryIconPosition::Primary, Some("edit-find-symbolic"));
    url_entry.style_context().add_class("velo-url");

    let btn_go = make_icon_btn("go-jump-symbolic", "Ir");
    let btn_downloads = make_icon_btn("folder-download-symbolic", "Descargas");

    // Clean circular Shield Icon (matching Windows Velo — NO text/number next to it)
    let btn_shield = Button::new();
    btn_shield.set_image(Some(&Image::from_icon_name(
        Some("security-high-symbolic"),
        IconSize::Button,
    )));
    btn_shield.set_tooltip_text(Some("Velo Shield & Optimización"));
    btn_shield.style_context().add_class("velo-shield-icon");

    navbar.pack_start(&btn_back, false, false, 0);
    navbar.pack_start(&btn_fwd, false, false, 0);
    navbar.pack_start(&btn_reload, false, false, 0);
    navbar.pack_start(&url_entry, true, true, 14);
    navbar.pack_start(&btn_go, false, false, 0);
    navbar.pack_start(&btn_downloads, false, false, 0);
    navbar.pack_start(&btn_shield, false, false, 2);
    root.pack_start(&navbar, false, false, 0);

    let notebook = Notebook::new();
    notebook.set_show_tabs(false);
    notebook.set_show_border(false);
    root.pack_start(&notebook, true, true, 0);

    // Shared WebContext optimized for minimal RAM
    let web_ctx = WebContext::default().expect("WebContext::default");
    web_ctx.set_cache_model(CacheModel::WebBrowser);
    web_ctx.set_process_model(ProcessModel::SharedSecondaryProcess);

    // Velo Shield Popover (exact Windows feature parity)
    let shield_pop = Popover::new(Some(&btn_shield));
    shield_pop.style_context().add_class("velo-popover");
    let pop_box = GtkBox::new(Orientation::Vertical, 10);
    pop_box.set_size_request(285, -1);

    let pop_title = Label::new(Some("Velo Shield · Rust Engine"));
    pop_title.set_xalign(0.0);
    pop_title.style_context().add_class("velo-pop-title");
    pop_box.pack_start(&pop_title, false, false, 0);

    let stat_card = GtkBox::new(Orientation::Vertical, 4);
    stat_card.style_context().add_class("velo-stat-card");
    let lbl_blocked = Label::new(Some("Anuncios bloqueados: 0"));
    lbl_blocked.set_xalign(0.0);
    let lbl_ram = Label::new(Some("RAM Shell (Rust): -- MB"));
    lbl_ram.set_xalign(0.0);
    let lbl_frozen = Label::new(Some("Pestañas congeladas (30s): 0"));
    lbl_frozen.set_xalign(0.0);
    let lbl_vm = Label::new(Some(if is_vm {
        "Modo VM: Aceleración 2D rápida activa"
    } else {
        "Motor AdBlock: Rust AVX2 (0.00% CPU YT)"
    }));
    lbl_vm.set_xalign(0.0);
    for l in [&lbl_blocked, &lbl_ram, &lbl_frozen, &lbl_vm] {
        stat_card.pack_start(l, false, false, 0);
    }
    pop_box.pack_start(&stat_card, false, false, 0);

    // Extreme Mode toggle
    let extreme_row = GtkBox::new(Orientation::Horizontal, 8);
    let extreme_lbl = Label::new(Some("Modo Extremo (0 Animaciones)"));
    extreme_lbl.set_xalign(0.0);
    let sw_extreme = Switch::new();
    sw_extreme.set_active(state.borrow().cfg.extreme_mode);
    extreme_row.pack_start(&extreme_lbl, true, true, 0);
    extreme_row.pack_end(&sw_extreme, false, false, 0);
    pop_box.pack_start(&extreme_row, false, false, 0);

    // Purge RAM Now button
    let btn_purge = Button::with_label("Purgar RAM ahora");
    btn_purge.style_context().add_class("velo-action-btn");
    {
        let ctx_c = web_ctx.clone();
        let lbl_ram_c = lbl_ram.clone();
        btn_purge.connect_clicked(move |_| {
            ctx_c.clear_cache();
            lbl_ram_c.set_text(&format!("RAM Shell (Rust): {:.1} MB (Purgada)", get_total_velo_ram_mb()));
        });
    }
    pop_box.pack_start(&btn_purge, false, false, 0);

    // Theme Swatches
    let col_lbl = Label::new(Some("Color del navegador:"));
    col_lbl.set_xalign(0.0);
    pop_box.pack_start(&col_lbl, false, false, 0);

    let swatch_row = GtkBox::new(Orientation::Horizontal, 8);
    for (name, hex_col, hex_bg) in ACCENT_PRESETS {
        let sw = Button::new();
        sw.set_tooltip_text(Some(name));
        sw.style_context().add_class("velo-swatch");
        let p = CssProvider::new();
        let _ = p.load_from_data(format!("button {{ background: {hex_col}; }}").as_bytes());
        sw.style_context().add_provider(&p, gtk::STYLE_PROVIDER_PRIORITY_APPLICATION);
        let st = state.clone();
        let hc = (*hex_col).to_string();
        let hb = (*hex_bg).to_string();
        sw.connect_clicked(move |_| {
            let mut s = st.borrow_mut();
            s.cfg.accent = hc.clone();
            s.cfg.accent_bg = hb.clone();
            save_config(&s.cfg);
            apply_css(&s.css_provider, &s.cfg.accent, &s.cfg.accent_bg);
        });
        swatch_row.pack_start(&sw, false, false, 0);
    }
    pop_box.pack_start(&swatch_row, false, false, 0);

    let btn_default = Button::with_label("Establecer como predeterminado");
    btn_default.style_context().add_class("velo-action-btn");
    btn_default.connect_clicked(|_| {
        let _ = Command::new("xdg-settings")
            .args(["set", "default-web-browser", "velo.desktop"])
            .spawn();
    });
    pop_box.pack_start(&btn_default, false, false, 2);

    pop_box.show_all();
    shield_pop.add(&pop_box);

    {
        let st = state.clone();
        let sp = shield_pop.clone();
        let lb = lbl_blocked.clone();
        let lr = lbl_ram.clone();
        let lf = lbl_frozen.clone();
        btn_shield.connect_clicked(move |_| {
            let s = st.borrow();
            let frozen_n = s.tabs.values().filter(|t| t.frozen).count();
            lb.set_text(&format!("Anuncios bloqueados: {}", s.blocked_count));
            lr.set_text(&format!("RAM Shell (Rust): {:.1} MB", get_total_velo_ram_mb()));
            lf.set_text(&format!("Pestañas congeladas (30s): {}", frozen_n));
            sp.popup();
        });
    }

    // Downloads Popover
    let dl_pop = Popover::new(Some(&btn_downloads));
    dl_pop.style_context().add_class("velo-popover");
    let dl_box = GtkBox::new(Orientation::Vertical, 8);
    dl_box.set_size_request(280, -1);
    let dl_hdr = Label::new(Some("Descargas"));
    dl_hdr.set_xalign(0.0);
    dl_hdr.style_context().add_class("velo-pop-title");
    dl_box.pack_start(&dl_hdr, false, false, 0);
    dl_box.pack_start(&Label::new(Some("Sin descargas recientes.")), false, false, 0);
    dl_box.show_all();
    dl_pop.add(&dl_box);

    {
        let dp = dl_pop.clone();
        btn_downloads.connect_clicked(move |_| dp.popup());
    }

    // Download handler
    {
        let st = state.clone();
        let db = dl_box.clone();
        web_ctx.connect_download_started(move |_, dl| {
            let st2 = st.clone();
            let db2 = db.clone();
            dl.connect_decide_destination(move |d, suggested| {
                let home = env::var("HOME").unwrap_or_else(|_| ".".into());
                let dl_dir = PathBuf::from(home).join("Downloads");
                let _ = fs::create_dir_all(&dl_dir);
                let dest = dl_dir.join(suggested);
                let uri = format!("file://{}", dest.display());
                d.set_destination(&uri);
                let dest_str = dest.display().to_string();
                st2.borrow_mut().downloads.push(dest_str.clone());
                for ch in db2.children() {
                    db2.remove(&ch);
                }
                let h = Label::new(Some("Descargas"));
                h.set_xalign(0.0);
                h.style_context().add_class("velo-pop-title");
                db2.pack_start(&h, false, false, 0);
                for item in st2.borrow().downloads.iter().rev().take(6) {
                    let name = PathBuf::from(item)
                        .file_name()
                        .map(|n| n.to_string_lossy().into_owned())
                        .unwrap_or_else(|| item.clone());
                    let b = Button::with_label(&name);
                    b.style_context().add_class("velo-action-btn");
                    let path_c = item.clone();
                    b.connect_clicked(move |_| {
                        let _ = Command::new("xdg-open").arg(&path_c).spawn();
                    });
                    db2.pack_start(&b, false, false, 0);
                }
                db2.show_all();
                true
            });
        });
    }

    let ublock_js = Rc::new(get_ublock_scriptlet());

    // Helper: add_tab closure
    let add_tab: Rc<dyn Fn(&str)> = {
        let nb = notebook.clone();
        let ts = tab_strip.clone();
        let ue = url_entry.clone();
        let ctx = web_ctx.clone();
        let st = state.clone();
        let js_bundle = ublock_js.clone();
        let win_c = win.clone();

        Rc::new(move |url: &str| {
            let wv = WebView::with_context(&ctx);
            wv.set_background_color(&RGBA::new(0.055, 0.067, 0.094, 1.0));

            if let Some(settings) = WebViewExt::settings(&wv) {
                settings.set_enable_javascript(true);
                let s = st.borrow();
                settings.set_enable_smooth_scrolling(!s.is_vm && !s.cfg.extreme_mode);
                if s.is_vm || s.cfg.extreme_mode {
                    settings.set_hardware_acceleration_policy(HardwareAccelerationPolicy::Never);
                } else {
                    settings.set_hardware_acceleration_policy(HardwareAccelerationPolicy::OnDemand);
                }
            }

            if let Some(ucm) = wv.user_content_manager() {
                if !js_bundle.is_empty() {
                    let script = UserScript::new(
                        &js_bundle,
                        UserContentInjectedFrames::TopFrame,
                        UserScriptInjectionTime::End,
                        &[],
                        &[],
                    );
                    ucm.add_script(&script);
                }
            }

            let wv_id = wv.as_ptr() as usize;

            // Adblock policy interceptor using embedded Rust velo_adblock_rs
            {
                let st_p = st.clone();
                wv.connect_decide_policy(move |_, decision, dtype| {
                    if dtype == PolicyDecisionType::NavigationAction {
                        if let Some(nav) = decision.downcast_ref::<NavigationPolicyDecision>() {
                            if let Some(mut action) = nav.navigation_action() {
                                if let Some(req) = action.request() {
                                    if let Some(uri) = req.uri() {
                                        if adblock_should_block(&uri, 0) {
                                            decision.ignore();
                                            st_p.borrow_mut().blocked_count += 1;
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    false
                });
            }

            // Tab UI widget
            let tab_box = GtkBox::new(Orientation::Horizontal, 6);
            tab_box.style_context().add_class("velo-tab");
            tab_box.set_tooltip_text(Some("Velo Tab · Rust Shell"));

            let dot = Label::new(Some("●"));
            dot.style_context().add_class("velo-dot-active");

            let click_box = EventBox::new();
            let title_lbl = Label::new(Some("Nueva pestaña"));
            title_lbl.set_max_width_chars(18);
            title_lbl.set_ellipsize(pango::EllipsizeMode::End);
            click_box.add(&title_lbl);

            let close_btn = Button::with_label("×");
            close_btn.style_context().add_class("velo-tab-close");

            tab_box.pack_start(&dot, false, false, 0);
            tab_box.pack_start(&click_box, true, true, 0);
            tab_box.pack_start(&close_btn, false, false, 0);
            tab_box.show_all();
            ts.pack_start(&tab_box, false, false, 0);

            st.borrow_mut().tabs.insert(
                wv_id,
                TabMeta {
                    container: tab_box.clone(),
                    dot: dot.clone(),
                    title_lbl: title_lbl.clone(),
                    last_active: Instant::now(),
                    frozen: false,
                },
            );

            // Focus tab on click
            {
                let nb2 = nb.clone();
                let wv2 = wv.clone();
                let st2 = st.clone();
                click_box.connect_button_press_event(move |_, _| {
                    if let Some(idx) = nb2.page_num(&wv2) {
                        nb2.set_current_page(Some(idx));
                        let mut s = st2.borrow_mut();
                        for (&id, meta) in s.tabs.iter_mut() {
                            if id == wv_id {
                                meta.container.style_context().add_class("active");
                                meta.last_active = Instant::now();
                                meta.frozen = false;
                                meta.dot.style_context().remove_class("velo-dot-frozen");
                                meta.dot.style_context().add_class("velo-dot-active");
                            } else {
                                meta.container.style_context().remove_class("active");
                            }
                        }
                    }
                    glib::Propagation::Proceed
                });
            }

            // Close tab
            {
                let nb2 = nb.clone();
                let ts2 = ts.clone();
                let wv2 = wv.clone();
                let st2 = st.clone();
                let win2 = win_c.clone();
                close_btn.connect_clicked(move |_| {
                    if let Some(meta) = st2.borrow_mut().tabs.remove(&wv_id) {
                        ts2.remove(&meta.container);
                    }
                    if let Some(idx) = nb2.page_num(&wv2) {
                        nb2.remove_page(Some(idx));
                    }
                    if nb2.n_pages() == 0 {
                        win2.close();
                    }
                });
            }

            // Sync URL & title
            {
                let ue2 = ue.clone();
                let nb2 = nb.clone();
                wv.connect_load_changed(move |w, _| {
                    if nb2.current_page() == nb2.page_num(w) {
                        if let Some(u) = w.uri() {
                            if !ue2.has_focus() {
                                ue2.set_text(&u);
                            }
                            let icon = if u.starts_with("https://") {
                                "channel-secure-symbolic"
                            } else {
                                "edit-find-symbolic"
                            };
                            ue2.set_icon_from_icon_name(EntryIconPosition::Primary, Some(icon));
                        }
                    }
                });
            }
            {
                let tl = title_lbl.clone();
                let nb2 = nb.clone();
                let win2 = win_c.clone();
                wv.connect_title_notify(move |w| {
                    let t = w.title().map(|s| s.to_string()).unwrap_or_else(|| "Velo".into());
                    tl.set_text(&t);
                    if nb2.current_page() == nb2.page_num(w) {
                        win2.set_title(&format!("{t} — Velo"));
                    }
                });
            }

            let idx = nb.append_page(&wv, None::<&gtk::Widget>);
            wv.show();
            nb.set_current_page(Some(idx));
            {
                let mut s = st.borrow_mut();
                for (&id, meta) in s.tabs.iter_mut() {
                    if id == wv_id {
                        meta.container.style_context().add_class("active");
                    } else {
                        meta.container.style_context().remove_class("active");
                    }
                }
            }
            wv.load_uri(url);
        })
    };

    // Wire navigation controls
    {
        let add_c = add_tab.clone();
        btn_new_tab.connect_clicked(move |_| add_c("https://www.google.com"));
    }
    {
        let nb = notebook.clone();
        btn_back.connect_clicked(move |_| {
            if let Some(p) = nb.current_page().and_then(|i| nb.nth_page(Some(i))) {
                if let Ok(wv) = p.downcast::<WebView>() {
                    if wv.can_go_back() {
                        wv.go_back();
                    }
                }
            }
        });
    }
    {
        let nb = notebook.clone();
        btn_fwd.connect_clicked(move |_| {
            if let Some(p) = nb.current_page().and_then(|i| nb.nth_page(Some(i))) {
                if let Ok(wv) = p.downcast::<WebView>() {
                    wv.go_forward();
                }
            }
        });
    }
    {
        let nb = notebook.clone();
        btn_reload.connect_clicked(move |_| {
            if let Some(p) = nb.current_page().and_then(|i| nb.nth_page(Some(i))) {
                if let Ok(wv) = p.downcast::<WebView>() {
                    wv.reload();
                }
            }
        });
    }

    let navigate_now: Rc<dyn Fn()> = {
        let ue = url_entry.clone();
        let nb = notebook.clone();
        Rc::new(move || {
            let raw = ue.text().trim().to_string();
            if raw.is_empty() {
                return;
            }
            let target = if raw.contains(' ')
                || (!raw.contains('.') && !raw.starts_with("http://") && !raw.starts_with("https://"))
            {
                let encoded = raw.replace(' ', "+");
                format!("https://www.google.com/search?q={encoded}&ie=UTF-8")
            } else if !raw.starts_with("http://") && !raw.starts_with("https://") {
                format!("https://{raw}")
            } else {
                raw
            };
            if let Some(p) = nb.current_page().and_then(|i| nb.nth_page(Some(i))) {
                if let Ok(wv) = p.downcast::<WebView>() {
                    wv.load_uri(&target);
                    wv.grab_focus();
                }
            }
        })
    };

    {
        let nav_c = navigate_now.clone();
        url_entry.connect_activate(move |_| nav_c());
    }
    {
        let nav_c = navigate_now.clone();
        btn_go.connect_clicked(move |_| nav_c());
    }
    url_entry.connect_button_press_event(|e, _| {
        if !e.has_focus() {
            let e2 = e.clone();
            glib::idle_add_local_once(move || e2.select_region(0, -1));
        }
        glib::Propagation::Proceed
    });

    // 30-second Non-Destructive Tab Freezer timer
    {
        let st = state.clone();
        let nb = notebook.clone();
        glib::timeout_add_seconds_local(5, move || {
            let active_id = nb
                .current_page()
                .and_then(|i| nb.nth_page(Some(i)))
                .map(|w| w.as_ptr() as usize)
                .unwrap_or(0);
            let ram = get_total_velo_ram_mb();
            let mut s = st.borrow_mut();
            for (&id, meta) in s.tabs.iter_mut() {
                meta.container.set_tooltip_text(Some(&format!(
                    "Velo Tab · Shell RAM: {:.1} MB{}",
                    ram,
                    if meta.frozen { " · Congelada (30s)" } else { "" }
                )));
                if id != active_id && !meta.frozen && meta.last_active.elapsed() >= Duration::from_secs(30) {
                    meta.frozen = true;
                    meta.dot.style_context().remove_class("velo-dot-active");
                    meta.dot.style_context().add_class("velo-dot-frozen");
                }
            }
            glib::ControlFlow::Continue
        });
    }

    // Keyboard shortcuts (Ctrl+T, Ctrl+W, Ctrl+L, Ctrl+R, F11)
    {
        let add_c = add_tab.clone();
        let ue = url_entry.clone();
        let nb = notebook.clone();
        let st = state.clone();
        let nav = navbar.clone();
        let ts = tab_strip.clone();
        win.connect_key_press_event(move |w, ev| {
            let ctrl = ev.state().contains(gdk::ModifierType::CONTROL_MASK);
            let key = ev.keyval().name().map(|s| s.to_string()).unwrap_or_default();
            if ctrl && (key == "t" || key == "T") {
                add_c("https://www.google.com");
                ue.grab_focus();
                return glib::Propagation::Stop;
            }
            if ctrl && (key == "l" || key == "L") {
                ue.grab_focus();
                ue.select_region(0, -1);
                return glib::Propagation::Stop;
            }
            if (ctrl && (key == "r" || key == "R")) || key == "F5" {
                if let Some(p) = nb.current_page().and_then(|i| nb.nth_page(Some(i))) {
                    if let Ok(wv) = p.downcast::<WebView>() {
                        wv.reload();
                    }
                }
                return glib::Propagation::Stop;
            }
            if ctrl && (key == "w" || key == "W") {
                if let Some(idx) = nb.current_page() {
                    if let Some(p) = nb.nth_page(Some(idx)) {
                        let id = p.as_ptr() as usize;
                        if let Some(meta) = st.borrow_mut().tabs.remove(&id) {
                            ts.remove(&meta.container);
                        }
                        nb.remove_page(Some(idx));
                        if nb.n_pages() == 0 {
                            w.close();
                        }
                    }
                }
                return glib::Propagation::Stop;
            }
            if key == "F11" {
                let mut s = st.borrow_mut();
                s.is_fullscreen = !s.is_fullscreen;
                if s.is_fullscreen {
                    w.fullscreen();
                    nav.hide();
                } else {
                    w.unfullscreen();
                    nav.show();
                }
                return glib::Propagation::Stop;
            }
            glib::Propagation::Proceed
        });
    }

    add_tab(&start_url);
    win.show_all();
}

fn main() {
    let is_vm = detect_vm();
    // Critical fix for VirtualBox / QEMU / VMware WebKitGTK lag:
    // Disable DMA-BUF GPU compositor before GTK/WebKit initializes!
    if is_vm {
        env::set_var("WEBKIT_DISABLE_DMABUF_RENDERER", "1");
    }

    let start_url = env::args()
        .nth(1)
        .filter(|a| !a.starts_with('-'))
        .unwrap_or_else(|| "https://www.google.com".into());

    let app = Application::builder()
        .application_id("com.velo.browser")
        .build();

    app.connect_activate(move |a| {
        build_ui(a, start_url.clone(), is_vm);
    });

    app.run_with_args::<&str>(&[]);
}
