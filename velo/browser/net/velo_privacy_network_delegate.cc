// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/browser/net/velo_privacy_network_delegate.h"

#include <string_view>

namespace velo {

namespace {

// Hard-blocked background Google Services & Chromium phone-home domains.
// Note: www.google.com is explicitly allowed for Google Search + AI Overview.
constexpr std::string_view kBlockedTelemetryHosts[] = {
    "clientservices.googleapis.com",
    "update.googleapis.com",
    "safebrowsing.googleapis.com",
    "safebrowsing.google.com",
    "sb-ssl.google.com",
    "optimizationguide-pa.googleapis.com",
    "content-autofill.googleapis.com",
    "clients1.google.com",
    "clients2.google.com",
    "clients3.google.com",
    "clients4.google.com",
    "clients5.google.com",
    "clients6.google.com",
    "uma.google.com",
    "crash2.clients.google.com",
    "chromesyncpasswords-pa.googleapis.com",
    "chromewebstore.googleapis.com",
    "clients2.googleusercontent.com",
    "pagead2.googlesyndication.com",
    "google-analytics.com",
    "doubleclick.net",
};

constexpr std::string_view kStrippedTrackingHeaders[] = {
    "X-Client-Data",
    "X-Chrome-UMA-Enabled",
    "X-Chrome-Connected",
    "X-Chrome-ID-Consistency-Request",
    "X-Chrome-Variations",
    "X-Goog-Api-Key",
    "RLZ-Header",
    "Sec-CH-UA-Full-Version-List",
    "Sec-CH-UA-WoW64",
    "Sec-CH-UA-Model",
};

}  // namespace

bool VeloPrivacyNetworkDelegate::ShouldBlockTelemetryEndpoint(const GURL& url) {
  if (!url.is_valid()) {
    return false;
  }

  for (std::string_view host : kBlockedTelemetryHosts) {
    if (url.DomainIs(host)) {
      return true;
    }
  }

  // Block telemetry reporting paths on www.google.com without breaking Search
  // or AI Overview async streaming endpoints (/async/*, /search*).
  if (url.DomainIs("google.com")) {
    const std::string_view path = url.path_piece();
    if (path == "/gen_204" || path == "/client_204" ||
        path.starts_with("/complete/search?client=chrome-omni")) {
      return true;
    }
  }

  return false;
}

void VeloPrivacyNetworkDelegate::StripTrackingHeaders(
    net::HttpRequestHeaders* headers) {
  if (!headers) {
    return;
  }
  for (std::string_view header : kStrippedTrackingHeaders) {
    headers->RemoveHeader(header);
  }
}

}  // namespace velo
