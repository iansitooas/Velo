// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_BROWSER_NET_VELO_PRIVACY_NETWORK_DELEGATE_H_
#define VELO_BROWSER_NET_VELO_PRIVACY_NETWORK_DELEGATE_H_

#include "net/http/http_request_headers.h"
#include "url/gurl.h"

namespace velo {

// Intercepts every outbound network request in the network service / loader
// pipeline to enforce Velo's strict Zero-Telemetry and Zero-Google-Services
// policy while keeping Google Search + AI Overview working seamlessly.
class VeloPrivacyNetworkDelegate {
 public:
  // Returns true if the request targets a Chromium/Google background telemetry,
  // UMA, SafeBrowsing, ComponentUpdater, or Variations endpoint and must be
  // aborted with `net::ERR_BLOCKED_BY_CLIENT` before opening a socket.
  static bool ShouldBlockTelemetryEndpoint(const GURL& url);

  // Strips tracking headers injected by Chromium (`X-Client-Data`, `RLZ`,
  // `X-Chrome-UMA-Enabled`, `X-Chrome-Connected`, high-entropy Client Hints)
  // while keeping standard Chrome User-Agent so Google Search serves AI Overview.
  static void StripTrackingHeaders(net::HttpRequestHeaders* headers);
};

}  // namespace velo

#endif  // VELO_BROWSER_NET_VELO_PRIVACY_NETWORK_DELEGATE_H_
