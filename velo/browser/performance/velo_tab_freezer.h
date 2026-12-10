// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_BROWSER_PERFORMANCE_VELO_TAB_FREEZER_H_
#define VELO_BROWSER_PERFORMANCE_VELO_TAB_FREEZER_H_

#include <memory>
#include <unordered_map>

#include "base/memory/raw_ptr.h"
#include "base/time/time.h"
#include "base/timer/timer.h"
#include "content/public/browser/web_contents.h"
#include "content/public/browser/web_contents_observer.h"

namespace velo {

// VeloTabFreezer manages ultra-low-latency background tab freezing.
//
// POLICY:
// - Background tabs inactive for >= 30 seconds are frozen via Blink's
//   PageLifecycle scheduler (`SetPageFrozen(true)`) and have their decoded
//   image/font caches trimmed while keeping the DOM and V8 heap resident.
// - Tabs are NEVER killed or discarded. Returning to a frozen tab wakes it
//   in < 1 millisecond without network reload or state loss.
// - Tabs actively playing audio or holding WebRTC capture streams are exempt
//   until media playback stops.
class VeloTabFreezer {
 public:
  static constexpr base::TimeDelta kFreezeDelay = base::Seconds(30);

  VeloTabFreezer();
  VeloTabFreezer(const VeloTabFreezer&) = delete;
  VeloTabFreezer& operator=(const VeloTabFreezer&) = delete;
  ~VeloTabFreezer();

  // Called when a tab enters the foreground (selected by user).
  // Immediately unfreezes the tab in <1ms and cancels any pending freeze timer.
  void OnTabActivated(content::WebContents* contents);

  // Called when a tab moves to the background (hidden).
  // Starts the 30-second countdown to freeze the tab.
  void OnTabHidden(content::WebContents* contents);

  // Called when a tab is closed to clean up tracking structures.
  void OnTabClosing(content::WebContents* contents);

  bool IsTabFrozen(content::WebContents* contents) const;

 private:
  struct TabState : public content::WebContentsObserver {
    TabState(content::WebContents* contents, VeloTabFreezer* owner);
    ~TabState() override;

    // content::WebContentsObserver:
    void OnAudioStateChanged(bool audible) override;
    void WebContentsDestroyed() override;

    raw_ptr<VeloTabFreezer> owner_;
    base::OneShotTimer freeze_timer_;
    bool is_frozen_ = false;
  };

  void AttemptFreezeTab(content::WebContents* contents);
  void UnfreezeTabImmediate(TabState* state);
  void TrimFrozenTabMemory(content::WebContents* contents);

  std::unordered_map<content::WebContents*, std::unique_ptr<TabState>> tabs_;
};

}  // namespace velo

#endif  // VELO_BROWSER_PERFORMANCE_VELO_TAB_FREEZER_H_
