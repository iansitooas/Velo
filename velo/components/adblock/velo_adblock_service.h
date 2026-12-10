// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_SERVICE_H_
#define VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_SERVICE_H_

#include <cstdint>
#include <string_view>

#include "base/no_destructor.h"
#include "url/gurl.h"

namespace velo {

// Thread-safe, lock-free singleton bridging C++ network throttles to the
// zero-allocation Rust uBlock Origin filter engine (`velo_adblock_rs`).
class VeloAdblockService {
 public:
  static VeloAdblockService* GetInstance();

  VeloAdblockService(const VeloAdblockService&) = delete;
  VeloAdblockService& operator=(const VeloAdblockService&) = delete;

  // Evaluates a network request in < 0.4 microseconds.
  // Can be safely called from the IO thread, UI thread, or Worker pool.
  bool ShouldBlockRequest(const GURL& request_url,
                          const GURL& first_party_url,
                          uint8_t resource_type) const;

  // Returns the zero-copy static cosmetic CSS ruleset to hide ad containers.
  std::string_view GetCosmeticCss() const;

 private:
  friend class base::NoDestructor<VeloAdblockService>;
  VeloAdblockService() = default;
  ~VeloAdblockService() = default;
};

}  // namespace velo

#endif  // VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_SERVICE_H_
