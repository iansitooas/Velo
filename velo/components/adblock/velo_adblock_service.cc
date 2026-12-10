// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/components/adblock/velo_adblock_service.h"

#include <cstddef>

extern "C" {
bool velo_adblock_should_block(const uint8_t* url_ptr,
                               size_t url_len,
                               const uint8_t* host_ptr,
                               size_t host_len,
                               const uint8_t* first_party_host_ptr,
                               size_t first_party_host_len,
                               uint8_t resource_type);

const uint8_t* velo_adblock_get_cosmetic_css(size_t* out_len);
}

namespace velo {

// static
VeloAdblockService* VeloAdblockService::GetInstance() {
  static base::NoDestructor<VeloAdblockService> instance;
  return instance.get();
}

bool VeloAdblockService::ShouldBlockRequest(const GURL& request_url,
                                            const GURL& first_party_url,
                                            uint8_t resource_type) const {
  if (!request_url.is_valid() || !request_url.SchemeIsHTTPOrHTTPS()) {
    return false;
  }

  const std::string_view spec = request_url.possibly_invalid_spec();
  const std::string_view host = request_url.host_piece();
  const std::string_view fp_host =
      first_party_url.is_valid() ? first_party_url.host_piece()
                                 : std::string_view();

  return velo_adblock_should_block(
      reinterpret_cast<const uint8_t*>(spec.data()), spec.size(),
      reinterpret_cast<const uint8_t*>(host.data()), host.size(),
      reinterpret_cast<const uint8_t*>(fp_host.data()), fp_host.size(),
      resource_type);
}

std::string_view VeloAdblockService::GetCosmeticCss() const {
  size_t len = 0;
  const uint8_t* ptr = velo_adblock_get_cosmetic_css(&len);
  return std::string_view(reinterpret_cast<const char*>(ptr), len);
}

}  // namespace velo
