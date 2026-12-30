#!/usr/bin/env bash
# The automated provision stage creates per-run Auth emails. The control-plane row must use those
# same addresses; a fixed template email would collide with a previous run's user_account_email_key.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
auto_sql="$repo_root/docs/operations/staging-ai-tenants-auto.sql"
provision="$repo_root/scripts/staging/provision.sh"

fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }

grep -qF "'__EMAIL_A__'" "$auto_sql" || fail 'auto SQL does not use the __EMAIL_A__ placeholder'
grep -qF "'__EMAIL_B__'" "$auto_sql" || fail 'auto SQL does not use the __EMAIL_B__ placeholder'
if grep -Eq "tenant-[ab]@staging\.invalid" "$auto_sql"; then
    fail 'auto SQL still contains a fixed template email'
fi

grep -qF 's/__EMAIL_A__/$EMAIL_A/g' "$provision" || fail 'provision does not substitute __EMAIL_A__'
grep -qF 's/__EMAIL_B__/$EMAIL_B/g' "$provision" || fail 'provision does not substitute __EMAIL_B__'

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

company_a='11111111-1111-4111-8111-111111111111'
company_b='22222222-2222-4222-8222-222222222222'
user_a='33333333-3333-4333-8333-333333333333'
user_b='44444444-4444-4444-8444-444444444444'
email_a='tenant-a-1700000000@staging.invalid'
email_b='tenant-b-1700000000@staging.invalid'

sed \
    -e "s/COMPANY_A_UUID/$company_a/g" \
    -e "s/COMPANY_B_UUID/$company_b/g" \
    -e "s/__USER_A_UUID__/$user_a/g" \
    -e "s/__USER_B_UUID__/$user_b/g" \
    -e "s/__EMAIL_A__/$email_a/g" \
    -e "s/__EMAIL_B__/$email_b/g" \
    "$auto_sql" > "$work/rendered.sql"

grep -qF "$email_a" "$work/rendered.sql" || fail 'rendered SQL does not contain the generated A email'
grep -qF "$email_b" "$work/rendered.sql" || fail 'rendered SQL does not contain the generated B email'
if grep -q '__EMAIL_' "$work/rendered.sql"; then
    fail 'rendered SQL still contains an email placeholder'
fi

printf 'staging provision email contract: all checks passed\n'
