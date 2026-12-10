#!/usr/bin/env python3
# ==============================================================================
# VELO BROWSER — CHROMIUM SOURCE TREE INJECTOR & BUILD ORCHESTRATOR
# Mounts //velo into a Chromium Stable checkout, wires hooks into //chrome,
# and configures out/Velo with AVX2 + ThinLTO + PGO.
# ==============================================================================

import argparse
import os
import shutil
import sys
from pathlib import Path

VELO_ROOT = Path(__file__).resolve().parent.parent


def stage_velo_into_chromium(chromium_src: Path) -> None:
    print(f"[*] Staging Velo core into {chromium_src}...")

    # 1. Copy //velo module into Chromium's src/velo
    dst_velo = chromium_src / "velo"
    if dst_velo.exists():
        shutil.rmtree(dst_velo)
    shutil.copytree(VELO_ROOT / "velo", dst_velo)

    # 2. Copy compiler flags into src/build/compiler/velo_optimizations.gni
    dst_compiler = chromium_src / "build" / "compiler"
    dst_compiler.mkdir(parents=True, exist_ok=True)
    shutil.copy2(
        VELO_ROOT / "build" / "compiler" / "velo_optimizations.gni",
        dst_compiler / "velo_optimizations.gni",
    )

    # 3. Copy production args.gn into src/out/Velo/args.gn
    out_dir = chromium_src / "out" / "Velo"
    out_dir.mkdir(parents=True, exist_ok=True)
    shutil.copy2(VELO_ROOT / "build" / "args.gn", out_dir / "args.gn")

    print("[+] Velo source tree & args.gn staged successfully.")


def print_integration_hooks() -> None:
    print(
        """
================================================================================
CHROMIUM HOOK POINTS (//chrome & //content integration):
================================================================================
1. Startup Flags (<1s launch):
   In `chrome/app/chrome_main_delegate.cc` -> `ChromeMainDelegate::BasicStartupComplete`:
     #include "velo/common/velo_features.h"
     velo::ApplyVeloEngineOptimizations(base::CommandLine::ForCurrentProcess());

2. 30-Second Non-Destructive Tab Freezer (NO 5-minute tab kill):
   In `chrome/browser/ui/tabs/tab_strip_model.cc` -> `TabStripModel::OnChange`:
     velo_tab_freezer_->OnTabActivated(new_contents);
     velo_tab_freezer_->OnTabHidden(old_contents);

3. Native Rust uBlock Adblocker + Zero-Telemetry Filter:
   In `chrome/renderer/url_loader_throttle_provider_impl.cc` -> `CreateThrottles`:
     throttles.push_back(std::make_unique<velo::VeloAdblockURLLoaderThrottle>(top_frame_origin));

4. Hardcoded Google Search (with native AI Overview):
   In `components/search_engines/template_url_prepopulate_data.cc`:
     Return only `velo::VeloGoogleSearchProvider` template URL.

5. Minimal UI (TabStrip + Back/Forward + Address Bar):
   In `chrome/browser/ui/views/frame/browser_view.cc`:
     Mount `velo::VeloMinimalToolbarView` instead of `ToolbarView`.
================================================================================
"""
    )


def main() -> int:
    parser = argparse.ArgumentParser(description="Velo Chromium Build Helper")
    parser.add_argument(
        "--chromium-src",
        type=Path,
        help="Path to Chromium src/ checkout to inject Velo into",
    )
    args = parser.parse_args()

    if args.chromium_src:
        if not (args.chromium_src / ".gn").exists():
            print(f"[!] Error: {args.chromium_src} does not look like a Chromium src/ directory.")
            return 1
        stage_velo_into_chromium(args.chromium_src)

    print_integration_hooks()
    return 0


if __name__ == "__main__":
    sys.exit(main())
