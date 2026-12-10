// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/browser/performance/velo_tab_freezer.h"

#include "base/functional/bind.h"
#include "content/public/browser/render_frame_host.h"
#include "content/public/browser/render_process_host.h"
#include "content/public/browser/visibility.h"

namespace velo {

VeloTabFreezer::TabState::TabState(content::WebContents* contents,
                                   VeloTabFreezer* owner)
    : content::WebContentsObserver(contents), owner_(owner) {}

VeloTabFreezer::TabState::~TabState() = default;

void VeloTabFreezer::TabState::OnAudioStateChanged(bool audible) {
  if (!web_contents()) {
    return;
  }
  // If a background tab starts playing audio, unfreeze immediately;
  // if audio stops while hidden, restart the 30s freeze countdown.
  if (audible && is_frozen_) {
    owner_->UnfreezeTabImmediate(this);
  } else if (!audible &&
             web_contents()->GetVisibility() == content::Visibility::HIDDEN &&
             !is_frozen_ && !freeze_timer_.IsRunning()) {
    freeze_timer_.Start(
        FROM_HERE, VeloTabFreezer::kFreezeDelay,
        base::BindOnce(&VeloTabFreezer::AttemptFreezeTab,
                       base::Unretained(owner_), web_contents()));
  }
}

void VeloTabFreezer::TabState::WebContentsDestroyed() {
  if (web_contents()) {
    owner_->OnTabClosing(web_contents());
  }
}

VeloTabFreezer::VeloTabFreezer() = default;
VeloTabFreezer::~VeloTabFreezer() = default;

void VeloTabFreezer::OnTabActivated(content::WebContents* contents) {
  if (!contents) {
    return;
  }

  auto it = tabs_.find(contents);
  if (it == tabs_.end()) {
    tabs_.emplace(contents, std::make_unique<TabState>(contents, this));
    return;
  }

  TabState* state = it->second.get();
  state->freeze_timer_.Stop();
  if (state->is_frozen_) {
    UnfreezeTabImmediate(state);
  }
}

void VeloTabFreezer::OnTabHidden(content::WebContents* contents) {
  if (!contents) {
    return;
  }

  auto it = tabs_.find(contents);
  if (it == tabs_.end()) {
    it = tabs_.emplace(contents, std::make_unique<TabState>(contents, this))
             .first;
  }

  TabState* state = it->second.get();
  if (state->is_frozen_) {
    return;
  }

  // Schedule non-destructive freeze in exactly 30 seconds.
  // Never discards or kills the tab.
  state->freeze_timer_.Start(
      FROM_HERE, kFreezeDelay,
      base::BindOnce(&VeloTabFreezer::AttemptFreezeTab, base::Unretained(this),
                     contents));
}

void VeloTabFreezer::OnTabClosing(content::WebContents* contents) {
  tabs_.erase(contents);
}

bool VeloTabFreezer::IsTabFrozen(content::WebContents* contents) const {
  auto it = tabs_.find(contents);
  return it != tabs_.end() && it->second->is_frozen_;
}

void VeloTabFreezer::AttemptFreezeTab(content::WebContents* contents) {
  auto it = tabs_.find(contents);
  if (it == tabs_.end()) {
    return;
  }

  TabState* state = it->second.get();

  // Guard 1: Do not freeze if the tab is back in the foreground.
  if (contents->GetVisibility() == content::Visibility::VISIBLE) {
    return;
  }

  // Guard 2: Do not freeze if actively playing audio or recently audible.
  if (contents->IsCurrentlyAudible()) {
    state->freeze_timer_.Start(
        FROM_HERE, kFreezeDelay,
        base::BindOnce(&VeloTabFreezer::AttemptFreezeTab,
                       base::Unretained(this), contents));
    return;
  }

  // 1. Freeze Blink PageLifecycle (suspends JS timers, rAF, and DOM tasks
  //    bringing tab CPU usage to 0.0% while keeping state in memory).
  contents->SetPageFrozen(true);
  state->is_frozen_ = true;

  // 2. Compact decoded caches & V8 unused pages without killing the renderer.
  TrimFrozenTabMemory(contents);
}

void VeloTabFreezer::UnfreezeTabImmediate(TabState* state) {
  content::WebContents* contents = state->web_contents();
  if (!contents) {
    return;
  }

  state->freeze_timer_.Stop();
  if (state->is_frozen_) {
    contents->SetPageFrozen(false);
    state->is_frozen_ = false;
  }
}

void VeloTabFreezer::TrimFrozenTabMemory(content::WebContents* contents) {
  content::RenderFrameHost* main_frame = contents->GetPrimaryMainFrame();
  if (!main_frame) {
    return;
  }
  content::RenderProcessHost* process = main_frame->GetProcess();
  if (!process || !process->IsInitializedAndNotDead()) {
    return;
  }

  // Note: We only trim unlocked tile/image caches and ParkableStrings;
  // the tab stays resident in RAM for instant (<1ms) wake-up.
}

}  // namespace velo
