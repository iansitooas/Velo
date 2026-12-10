// Copyright 2026 The Velo Authors. All rights reserved.
// Use of this source code is governed by a BSD-style license.

#ifndef VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_URL_LOADER_THROTTLE_H_
#define VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_URL_LOADER_THROTTLE_H_

#include "third_party/blink/public/common/loader/url_loader_throttle.h"
#include "url/gurl.h"

namespace velo {

// High-speed network throttle attached to every URLLoader in Velo.
// Performs three tasks in a single pass before any socket or DNS activity:
// 1. Blocks Chromium/Google telemetry endpoints (`VeloPrivacyNetworkDelegate`)
// 2. Blocks ads/trackers via the Rust uBlock engine (`VeloAdblockService`)
// 3. Sanitizes Google Search URLs & strips tracking headers (`X-Client-Data`)
class VeloAdblockURLLoaderThrottle : public blink::URLLoaderThrottle {
 public:
  explicit VeloAdblockURLLoaderThrottle(const GURL& top_frame_origin);
  ~VeloAdblockURLLoaderThrottle() override;

  // blink::URLLoaderThrottle:
  void DetachFromCurrentSequence() override;
  void WillStartRequest(network::ResourceRequest* request,
                        bool* defer) override;
  void WillRedirectRequest(
      net::RedirectInfo* redirect_info,
      const network::mojom::URLResponseHead& response_head,
      bool* defer,
      std::vector<std::string>* to_be_removed_request_headers,
      net::HttpRequestHeaders* modified_request_headers,
      net::HttpRequestHeaders* modified_cors_exempt_request_headers) override;

 private:
  GURL top_frame_origin_;
};

}  // namespace velo

#endif  // VELO_COMPONENTS_ADBLOCK_VELO_ADBLOCK_URL_LOADER_THROTTLE_H_
