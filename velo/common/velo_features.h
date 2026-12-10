// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_COMMON_VELO_FEATURES_H_
#define VELO_COMMON_VELO_FEATURES_H_

#include "base/command_line.h"
#include "base/feature_list.h"

namespace velo {

// Hardcoded Velo runtime feature flags
BASE_DECLARE_FEATURE(kVeloInstantStartup);
BASE_DECLARE_FEATURE(kVeloTabFreezer30s);
BASE_DECLARE_FEATURE(kVeloNativeAdblock);
BASE_DECLARE_FEATURE(kVeloZeroTelemetry);

// Applies low-level V8, Blink, Viz compositor, and privacy command-line flags
// during ContentMainRunner initialization (<0.2ms execution time).
void ApplyVeloEngineOptimizations(base::CommandLine* command_line);

}  // namespace velo

#endif  // VELO_COMMON_VELO_FEATURES_H_
