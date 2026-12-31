import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

/**
 * Markers that must never reach a browser bundle.
 *
 * Server-only credential markers must never reach a browser bundle: database URLs, service-role
 * markers, the modern `sb_secret_` key prefix (with a long random suffix) and an OIDC client secret.
 */
export const FORBIDDEN_MARKERS = [
  'service_role',
  'OIDC_CLIENT_SECRET',
  'client_secret',
  'postgres://',
  'postgresql://',
  'c2VydmljZV9yb2xl', // base64("service_role")
  'InJvbGUiOiJzZXJ2aWNlX3JvbGUi', // base64 fragment of {"role":"service_role"}
];

/**
 * A real modern secret key has a long random suffix; matching the prefix alone is not enough.
 */
const SECRET_KEY_PATTERN = /sb_secret_[A-Za-z0-9_-]{20,}/;

/** Returns every forbidden marker present in a string. */
export function scanText(text) {
  const found = FORBIDDEN_MARKERS.filter((marker) => text.includes(marker));

  if (SECRET_KEY_PATTERN.test(text)) {
    found.push('sb_secret_ key');
  }

  return found;
}

/** Scans the built JavaScript, CSS and HTML. Returns `{ file, marker }` for every violation. */
export function scanBundle(distDirectory) {
  const files = [];

  const walk = (directory) => {
    for (const entry of readdirSync(directory)) {
      const full = join(directory, entry);

      if (statSync(full).isDirectory()) {
        walk(full);
      } else if (/\.(js|mjs|css|html)$/.test(entry)) {
        files.push(full);
      }
    }
  };

  walk(distDirectory);

  const violations = [];

  for (const file of files) {
    for (const marker of scanText(readFileSync(file, 'utf8'))) {
      violations.push({ file, marker });
    }
  }

  return violations;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const dist = join(process.cwd(), 'dist');
  const violations = scanBundle(dist);

  if (violations.length > 0) {
    console.error('Bundle scan failed. A forbidden marker reached the browser bundle:');

    for (const violation of violations) {
      console.error(`  ${violation.marker} in ${violation.file}`);
    }

    process.exit(1);
  }

  console.log('Bundle scan passed: no server-only credential marker found.');
}
