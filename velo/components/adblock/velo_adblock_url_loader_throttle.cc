// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#include "velo/components/adblock/velo_adblock_url_loader_throttle.h"

#include "net/base/net_errors.h"
#include "services/network/public/cpp/resource_request.h"
#include "velo/browser/net/velo_privacy_network_delegate.h"
#include "velo/browser/search/velo_google_search_provider.h"
#include "velo/components/adblock/velo_adblock_service.h"

namespace velo {

VeloAdblockURLLoaderThrottle::VeloAdblockURLLoaderThrottle(
    const GURL& top_frame_origin)
    : top_frame_origin_(top_frame_origin) {}

VeloAdblockURLLoaderThrottle::~VeloAdblockURLLoaderThrottle() = default;

void VeloAdblockURLLoaderThrottle::DetachFromCurrentSequence() {}

void VeloAdblockURLLoaderThrottle::WillStartRequest(
    network::ResourceRequest* request,
    bool* defer) {
  *defer = false;

  // 1. Block telemetry, SafeBrowsing, UMA, and Google background services
  if (VeloPrivacyNetworkDelegate::ShouldBlockTelemetryEndpoint(request->url)) {
    delegate_->CancelWithError(net::ERR_BLOCKED_BY_CLIENT,
                               "VeloZeroTelemetry");
    return;
  }

  // 2. Evaluate against the Rust uBlock Origin engine (<0.4 microseconds)
  const uint8_t resource_type =
      static_cast<uint8_t>(request->destination);
  if (VeloAdblockService::GetInstance()->ShouldBlockRequest(
          request->url, top_frame_origin_, resource_type)) {
    delegate_->CancelWithError(net::ERR_BLOCKED_BY_CLIENT, "VeloAdblockRust");
    return;
  }

  // 3. Sanitize Google Search URLs (strip RLZ/AQS while keeping AI Overview)
  request->url = VeloGoogleSearchProvider::SanitizeGoogleSearchUrl(request->url);

  // 4. Strip X-Client-Data and Google tracking headers
  VeloPrivacyNetworkDelegate::StripTrackingHeaders(&request->headers);
  VeloPrivacyNetworkDelegate::StripTrackingHeaders(
      &request->cors_exempt_headers);
}

void VeloAdblockURLLoaderThrottle::WillRedirectRequest(
    net::RedirectInfo* redirect_info,
    const network::mojom::URLResponseHead& /*response_head*/,
    bool* defer,
    std::vector<std::string>* to_be_removed_request_headers,
    net::HttpRequestHeaders* /*modified_request_headers*/,
    net::HttpRequestHeaders* /*modified_cors_exempt_request_headers*/) {
  *defer = false;

  if (VeloPrivacyNetworkDelegate::ShouldBlockTelemetryEndpoint(
          redirect_info->new_url) ||
      VeloAdblockService::GetInstance()->ShouldBlockRequest(
          redirect_info->new_url, top_frame_origin_, /*subresource=*/6)) {
    delegate_->CancelWithError(net::ERR_BLOCKED_BY_CLIENT,
                               "VeloAdblockRedirect");
    return;
  }

  to_be_removed_request_headers->emplace_back("X-Client-Data");
  to_be_removed_request_headers->emplace_back("X-Chrome-UMA-Enabled");
  to_be_removed_request_headers->emplace_back("X-Chrome-Connected");
}

}  // namespace velo
