// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/browser/ui/views/velo_minimal_toolbar_view.h"

#include <memory>
#include <string>

#include "base/strings/utf_string_conversions.h"
#include "ui/events/event.h"
#include "ui/events/keycodes/keyboard_codes.h"
#include "ui/gfx/geometry/insets.h"
#include "ui/views/background.h"
#include "ui/views/controls/button/md_text_button.h"
#include "ui/views/layout/box_layout.h"
#include "velo/browser/search/velo_google_search_provider.h"

namespace velo {

namespace {
constexpr SkColor kToolbarBgColor = SkColorSetRGB(15, 17, 21);
constexpr SkColor kAddressBarBgColor = SkColorSetRGB(26, 29, 36);
constexpr SkColor kTextColor = SkColorSetRGB(236, 240, 248);
}  // namespace

VeloMinimalToolbarView::VeloMinimalToolbarView(NavigateCallback on_navigate,
                                               NavActionCallback on_back,
                                               NavActionCallback on_forward)
    : on_navigate_(std::move(on_navigate)),
      on_back_(std::move(on_back)),
      on_forward_(std::move(on_forward)) {
  SetBackground(views::CreateSolidBackground(kToolbarBgColor));

  auto* layout = SetLayoutManager(std::make_unique<views::BoxLayout>(
      views::BoxLayout::Orientation::kHorizontal, gfx::Insets::VH(6, 8),
      /*between_child_spacing=*/6));
  layout->set_cross_axis_alignment(
      views::BoxLayout::CrossAxisAlignment::kCenter);

  // 1. Back Button
  back_button_ = AddChildView(std::make_unique<views::MdTextButton>(
      base::BindRepeating(
          [](VeloMinimalToolbarView* self) {
            if (self->on_back_) {
              self->on_back_.Run();
            }
          },
          base::Unretained(this)),
      u"\x2190"));

  // 2. Forward Button
  forward_button_ = AddChildView(std::make_unique<views::MdTextButton>(
      base::BindRepeating(
          [](VeloMinimalToolbarView* self) {
            if (self->on_forward_) {
              self->on_forward_.Run();
            }
          },
          base::Unretained(this)),
      u"\x2192"));

  // 3. Minimalist Address Bar (Direct URL or Google Search w/ AI Overview)
  auto address_bar = std::make_unique<views::Textfield>();
  address_bar->set_controller(this);
  address_bar->SetPlaceholderText(u"Search Google or type a URL");
  address_bar->SetBackgroundColor(kAddressBarBgColor);
  address_bar->SetTextColor(kTextColor);
  address_bar_ = AddChildView(std::move(address_bar));

  // Stretch only the address bar across the remaining width
  layout->SetFlexForView(address_bar_, 1);
}

VeloMinimalToolbarView::~VeloMinimalToolbarView() = default;

void VeloMinimalToolbarView::SetDisplayedUrl(const GURL& url) {
  if (!address_bar_ || address_bar_->HasFocus()) {
    return;
  }
  address_bar_->SetText(base::UTF8ToUTF16(url.spec()));
}

void VeloMinimalToolbarView::SetNavigationState(bool can_go_back,
                                                bool can_go_forward) {
  if (back_button_) {
    back_button_->SetEnabled(can_go_back);
  }
  if (forward_button_) {
    forward_button_->SetEnabled(can_go_forward);
  }
}

void VeloMinimalToolbarView::FocusAddressBar() {
  if (address_bar_) {
    address_bar_->RequestFocus();
    address_bar_->SelectAll(/*reversed=*/false);
  }
}

bool VeloMinimalToolbarView::HandleKeyEvent(views::Textfield* sender,
                                            const ui::KeyEvent& key_event) {
  if (sender == address_bar_ && key_event.type() == ui::ET_KEY_PRESSED &&
      key_event.key_code() == ui::VKEY_RETURN) {
    const std::string raw_input = base::UTF16ToUTF8(address_bar_->GetText());
    const GURL target_url =
        VeloGoogleSearchProvider::ResolveOmniboxInput(raw_input);
    if (on_navigate_ && target_url.is_valid()) {
      on_navigate_.Run(target_url);
    }
    return true;
  }
  return false;
}

}  // namespace velo
