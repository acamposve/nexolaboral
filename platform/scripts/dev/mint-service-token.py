#!/usr/bin/env python3
"""F0 development helper: mint a PlatformServiceToken v1.

This is a temporary bridge for local/stage smoke tests (ADR-001). It is NOT end-user
authentication and must not be exposed to browsers or used as the production token issuer.

The signing secret is read from an environment variable and never accepted on the command line.

Example:
    PLATFORM_SERVICE_TOKEN_SECRET=... \
        python3 scripts/dev/mint-service-token.py \
            --app avila --tenant 11111111-1111-1111-1111-111111111111
"""

import argparse
import base64
import hashlib
import hmac
import json
import os
import sys
import time
import uuid


def base64url(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app", required=True, help="Registered app key, e.g. avila")
    parser.add_argument("--tenant", required=True, help="Platform tenant UUID")
    parser.add_argument(
        "--secret-env",
        default="PLATFORM_SERVICE_TOKEN_SECRET",
        help="Environment variable containing the HMAC secret",
    )
    parser.add_argument(
        "--ttl-seconds",
        type=int,
        default=300,
        help="Token lifetime in seconds (default 300, maximum 900)",
    )
    return parser.parse_args()


def main() -> int:
    args = parse_args()

    if not args.app or not args.app.strip():
        print("--app is required", file=sys.stderr)
        return 2

    try:
        tenant = uuid.UUID(args.tenant)
    except ValueError:
        print("--tenant must be a UUID", file=sys.stderr)
        return 2

    if args.ttl_seconds <= 0 or args.ttl_seconds > 900:
        print("--ttl-seconds must be between 1 and 900", file=sys.stderr)
        return 2

    secret = os.environ.get(args.secret_env)
    if not secret:
        print(f"Environment variable {args.secret_env} is required", file=sys.stderr)
        return 2

    now = int(time.time())
    payload = {
        "app": args.app.strip(),
        "tid": str(tenant),
        "iat": now,
        "exp": now + args.ttl_seconds,
        "jti": uuid.uuid4().hex,
    }
    encoded_payload = base64url(json.dumps(payload, separators=(",", ":")).encode("utf-8"))
    signing_input = f"v1.{encoded_payload}"
    signature = hmac.new(
        secret.encode("utf-8"),
        signing_input.encode("ascii"),
        hashlib.sha256,
    ).digest()

    print(f"{signing_input}.{base64url(signature)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
