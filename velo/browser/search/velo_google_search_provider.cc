// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/browser/search/velo_google_search_provider.h"

#include <string_view>
#include <vector>

#include "base/strings/escape.h"
#include "base/strings/string_split.h"
#include "base/strings/string_util.h"
#include "net/base/url_util.h"

namespace velo {

namespace {

bool LooksLikeDirectUrl(std::string_view input) {
  if (input.find(' ') != std::string_view::npos) {
    return false;
  }
  if (base::StartsWith(input, "http://", base::CompareCase::INSENSITIVE_ASCII) ||
      base::StartsWith(input, "https://", base::CompareCase::INSENSITIVE_ASCII) ||
      base::StartsWith(input, "velo://", base::CompareCase::INSENSITIVE_ASCII) ||
      base::StartsWith(input, "chrome://", base::CompareCase::INSENSITIVE_ASCII) ||
      base::StartsWith(input, "localhost", base::CompareCase::INSENSITIVE_ASCII)) {
    return true;
  }
  const size_t dot_pos = input.find('.');
  return dot_pos != std::string_view::npos && dot_pos > 0 &&
         dot_pos < input.size() - 1;
}

}  // namespace

GURL VeloGoogleSearchProvider::ResolveOmniboxInput(
    const std::string& raw_input) {
  std::string trimmed;
  base::TrimWhitespaceASCII(raw_input, base::TRIM_ALL, &trimmed);
  if (trimmed.empty()) {
    return GURL("https://www.google.com/");
  }

  if (LooksLikeDirectUrl(trimmed)) {
    GURL candidate(trimmed);
    if (!candidate.has_scheme()) {
      candidate = GURL("https://" + trimmed);
    }
    if (candidate.is_valid()) {
      return candidate;
    }
  }

  // Construct clean Google Search URL supporting native AI Overview
  // (No udm=14 web-only downgrade; no RLZ/AQS telemetry parameters).
  const std::string encoded_query =
      base::EscapeQueryParamValue(trimmed, /*use_plus=*/true);
  return GURL("https://www.google.com/search?q=" + encoded_query + "&ie=UTF-8");
}

GURL VeloGoogleSearchProvider::SanitizeGoogleSearchUrl(const GURL& url) {
  if (!url.is_valid() || !url.DomainIs("google.com") ||
      url.path_piece() != "/search") {
    return url;
  }

  static constexpr std::string_view kTrackingParams[] = {
      "rlz",     "aqs",      "gs_lcrp", "sourceid",
      "sclient", "client",   "ei",      "ved",
      "oq",      "gs_lp",    "uact",
  };

  std::string new_query;
  for (net::QueryIterator it(url); !it.IsAtEnd(); it.Advance()) {
    std::string_view key = it.GetKey();
    bool is_tracking = false;
    for (std::string_view blocked : kTrackingParams) {
      if (key == blocked) {
        is_tracking = true;
        break;
      }
    }
    if (is_tracking) {
      continue;
    }
    if (!new_query.empty()) {
      new_query.push_back('&');
    }
    new_query.append(key);
    new_query.push_back('=');
    new_query.append(it.GetValue());
  }

  GURL::Replacements replacements;
  replacements.SetQueryStr(new_query);
  return url.ReplaceComponents(replacements);
}

}  // namespace velo
