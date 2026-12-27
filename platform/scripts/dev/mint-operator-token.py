#!/usr/bin/env python3
"""F0.1 development helper: mint a PlatformOperatorToken (op1.*).

This is a temporary administrative bridge for local/stage only. It is NOT end-user
authentication and must not be exposed to browsers or used as the production token issuer.

The signing secret is read from an environment variable and never accepted on the command line.

Example:
    PLATFORM_OPERATOR_TOKEN_SECRET=... \
        python3 scripts/dev/mint-operator-token.py \
            --subject acamposve --scope platform.admin --scope platform.audit.read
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
    parser.add_argument("--subject", required=True, help="Operator subject, e.g. acamposve")
    parser.add_argument(
        "--scope",
        action="append",
        dest="scopes",
        required=True,
        help="Scope to grant; repeat for multiple scopes (e.g. platform.admin)",
    )
    parser.add_argument(
        "--secret-env",
        default="PLATFORM_OPERATOR_TOKEN_SECRET",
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

    if not args.subject or not args.subject.strip():
        print("--subject is required", file=sys.stderr)
        return 2

    if not args.scopes or any(not scope.strip() for scope in args.scopes):
        print("at least one non-blank --scope is required", file=sys.stderr)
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
        "sub": args.subject.strip(),
        "scp": list(dict.fromkeys(scope.strip() for scope in args.scopes)),
        "iat": now,
        "exp": now + args.ttl_seconds,
        "jti": uuid.uuid4().hex,
    }
    encoded_payload = base64url(json.dumps(payload, separators=(",", ":")).encode("utf-8"))
    signing_input = f"op1.{encoded_payload}"
    signature = hmac.new(
        secret.encode("utf-8"),
        signing_input.encode("ascii"),
        hashlib.sha256,
    ).digest()

    print(f"{signing_input}.{base64url(signature)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
