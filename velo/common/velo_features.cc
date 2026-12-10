// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/common/velo_features.h"

namespace velo {

BASE_FEATURE(kVeloInstantStartup,
             "VeloInstantStartup",
             base::FEATURE_ENABLED_BY_DEFAULT);

// Tab freezing after 30 seconds of background inactivity.
// NOTE: Tab killing/discarding is strictly disabled by design so tab switching
// remains instantaneous (<1ms wake-up) without reloading state.
BASE_FEATURE(kVeloTabFreezer30s,
             "VeloTabFreezer30s",
             base::FEATURE_ENABLED_BY_DEFAULT);

BASE_FEATURE(kVeloNativeAdblock,
             "VeloNativeAdblock",
             base::FEATURE_ENABLED_BY_DEFAULT);

BASE_FEATURE(kVeloZeroTelemetry,
             "VeloZeroTelemetry",
             base::FEATURE_ENABLED_BY_DEFAULT);

void ApplyVeloEngineOptimizations(base::CommandLine* command_line) {
  // 1. Sub-1s Startup, Zero Preloading/Prefetching, & Low-Memory Architecture
  static constexpr const char* kVeloSpeedSwitches[] = {
      "no-first-run",
      "no-default-browser-check",
      "no-pings",
      "no-service-autorun",
      "disable-background-networking",
      "disable-component-update",
      "disable-domain-reliability",
      "disable-breakpad",
      "disable-crash-reporter",
      "disable-client-side-phishing-detection",
      "disable-default-apps",
      "disable-extensions",
      "disable-sync",
      "disable-speech-api",
      "metrics-recording-only",
      "no-report-upload",
      // Disable background page preloading & speculative DNS/socket preconnect
      "dns-prefetch-disable",
      // Consolidate iframe/site processes so tabs don't spawn dozens of isolated processes
      "process-per-site",
      "disable-site-isolation-trials",
      // Low-Latency Network Pipeline (QUIC / HTTP3 + Async DNS + TCP Fast Open)
      "enable-quic",
      "enable-tcp-fast-open",
      "enable-async-dns",
      // GPU, Compositor & Zero-Copy Video Overlays
      "enable-gpu-rasterization",
      "enable-zero-copy",
      "enable-oop-rasterization",
      "enable-gpu-memory-buffer-video-frames",
      "enable-native-gpu-memory-buffers",
      "enable-checker-imaging",
      "ignore-gpu-blocklist",
      "enable-accelerated-video-decode",
      "enable-accelerated-mjpeg-decode",
      "enable-direct-composition-video-overlays",
  };

  for (const char* sw : kVeloSpeedSwitches) {
    if (!command_line->HasSwitch(sw)) {
      command_line->AppendSwitch(sw);
    }
  }

  // 2. Process, Cache & Memory Cap Tuning (<400MB RAM for 10 active tabs)
  command_line->AppendSwitchASCII("renderer-process-limit", "4");
  command_line->AppendSwitchASCII("num-raster-threads", "2");
  command_line->AppendSwitchASCII("disk-cache-size", "33554432");
  command_line->AppendSwitchASCII("media-cache-size", "16777216");
  command_line->AppendSwitchASCII(
      "enable-hardware-overlays",
      "single-fullscreen,single-on-top,underlay");

  // 3. V8 JIT, Heap Compaction & Size Optimization
  command_line->AppendSwitchASCII(
      "js-flags",
      "--maglev "
      "--sparkplug "
      "--turbofan "
      "--turbo-fast-api-calls "
      "--optimize-for-size "
      "--concurrent-recompilation "
      "--concurrent-marking "
      "--parallel-scavenge "
      "--lazy-feedback-allocation "
      "--wasm-tier-up "
      "--max-semi-space-size=8");

  // 4. Blink, Viz & Memory Reclaimer Feature Overrides
  command_line->AppendSwitchASCII(
      "enable-features",
      "V8VmFuture,"
      "ThreadedPreloadScanner,"
      "PrecompileInlineScripts,"
      "OptimizeDataUrls,"
      "CanvasOopRasterization,"
      "RawDraw,"
      "UseSkiaRenderer,"
      "UiGpuRasterization,"
      "CompositeBGColorAnimation,"
      "MainThreadCompositingPriority,"
      "BlinkHeapCompaction,"
      "PartitionAllocMemoryReclaimer,"
      "CompressParkableStrings,"
      "BackForwardCache,"
      "HttpCacheNoVarySearch,"
      "AvoidUnnecessaryBeforeUnloadCheckSync,"
      "AlignWakeUps,"
      "QuickIntensiveWakeUpThrottlingAfterLoading,"
      "ThrottleDisplayNoneAndVisibilityHiddenCrossOriginIframes");

  // Disable Speculative Page Preloading (Prerender2 / NoStatePrefetch),
  // Per-Iframe Process Isolation overhead, and background Google services.
  command_line->AppendSwitchASCII(
      "disable-features",
      "Prerender2,"
      "NoStatePrefetch,"
      "NetworkPrediction,"
      "SpeculativeServiceWorkerWarmUp,"
      "OmniboxTriggerForPrerender2,"
      "IsolateOrigins,"
      "site-per-process,"
      "AutofillServerCommunication,"
      "OptimizationHints,"
      "OptimizationGuideModelDownloading,"
      "OptimizationTargetPrediction,"
      "Translate,"
      "MediaRouter,"
      "CalculateNativeWinOcclusion,"
      "SafeBrowsing,"
      "ChromeLabs,"
      "SidePanelPinning,"
      "LensOverlay,"
      "SpareRendererForSitePerProcess,"
      "HeavyAdIntervention,"
      "PrivacySandboxSettings4,"
      "TopicsAPI,"
      "Fledge,"
      "AttributionReportingCrossAppWeb");
}

}  // namespace velo
