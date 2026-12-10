// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_BROWSER_SEARCH_VELO_GOOGLE_SEARCH_PROVIDER_H_
#define VELO_BROWSER_SEARCH_VELO_GOOGLE_SEARCH_PROVIDER_H_

#include <string>
#include "url/gurl.h"

namespace velo {

// Hardcodes Google Search as the sole, immutable search engine in Velo.
//
// DESIGN:
// - Removes Bing, DuckDuckGo, Yahoo, Yandex, Ecosia, and custom engines.
// - Preserves native Google AI Overview (SGE) by using a clean, standard query
//   URL (`https://www.google.com/search?q=...&ie=UTF-8`) without `udm=14`
//   while stripping telemetry tokens (`rlz=`, `aqs=`, `gs_lcrp=`, `client=`).
class VeloGoogleSearchProvider {
 public:
  static constexpr char kEngineName[] = "Google";
  static constexpr char kKeyword[] = "google.com";
  static constexpr char kSearchUrlTemplate[] =
      "https://www.google.com/search?q={searchTerms}&ie=UTF-8";
  static constexpr char kSuggestUrlTemplate[] =
      "https://www.google.com/complete/search?client=chrome&q={searchTerms}";

  // Resolves an Omnibox input string into either a direct navigation URL
  // or a clean Google Search URL with native AI Overview support.
  static GURL ResolveOmniboxInput(const std::string& raw_input);

  // Strips Google tracking query parameters (`rlz`, `aqs`, `gs_lcrp`, `ved`,
  // `ei`, `sclient`) if present on outbound search navigations while preserving
  // query parameters needed for AI Overview rendering.
  static GURL SanitizeGoogleSearchUrl(const GURL& url);
};

}  // namespace velo

#endif  // VELO_BROWSER_SEARCH_VELO_GOOGLE_SEARCH_PROVIDER_H_
