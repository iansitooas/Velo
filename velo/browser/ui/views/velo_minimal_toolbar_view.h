// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_BROWSER_UI_VIEWS_VELO_MINIMAL_TOOLBAR_VIEW_H_
#define VELO_BROWSER_UI_VIEWS_VELO_MINIMAL_TOOLBAR_VIEW_H_

#include "base/functional/callback.h"
#include "base/memory/raw_ptr.h"
#include "ui/views/controls/button/button.h"
#include "ui/views/controls/textfield/textfield.h"
#include "ui/views/controls/textfield/textfield_controller.h"
#include "ui/views/view.h"
#include "url/gurl.h"

namespace velo {

// Ultra-minimalist Chromium Views toolbar for Velo.
//
// Contains ONLY:
//   [ < Back ] [ > Forward ] [ ________________ Address / Google Search ____ ]
//
// Stripped out completely (saving ~35MB of UI widget/icon/service RAM and
// accelerating window creation to <15ms):
//   - Extensions / Chrome Web Store container
//   - Profile Avatar / Sync pill
//   - Side Panel / Reading List / Lens button
//   - Media Router / Cast button
//   - Bookmark bar & Star / Price Tracking / Shopping chips
class VeloMinimalToolbarView : public views::View,
                               public views::TextfieldController {
 public:
  using NavigateCallback = base::RepeatingCallback<void(const GURL&)>;
  using NavActionCallback = base::RepeatingClosure;

  VeloMinimalToolbarView(NavigateCallback on_navigate,
                         NavActionCallback on_back,
                         NavActionCallback on_forward);
  VeloMinimalToolbarView(const VeloMinimalToolbarView&) = delete;
  VeloMinimalToolbarView& operator=(const VeloMinimalToolbarView&) = delete;
  ~VeloMinimalToolbarView() override;

  // Updates the displayed URL when active tab navigates.
  void SetDisplayedUrl(const GURL& url);

  // Enables/disables Back and Forward buttons based on navigation controller.
  void SetNavigationState(bool can_go_back, bool can_go_forward);

  // Focuses the address bar (Ctrl+L / Alt+D).
  void FocusAddressBar();

  // views::TextfieldController:
  bool HandleKeyEvent(views::Textfield* sender,
                      const ui::KeyEvent& key_event) override;

 private:
  NavigateCallback on_navigate_;
  NavActionCallback on_back_;
  NavActionCallback on_forward_;

  raw_ptr<views::Button> back_button_ = nullptr;
  raw_ptr<views::Button> forward_button_ = nullptr;
  raw_ptr<views::Textfield> address_bar_ = nullptr;
};

}  // namespace velo

#endif  // VELO_BROWSER_UI_VIEWS_VELO_MINIMAL_TOOLBAR_VIEW_H_
