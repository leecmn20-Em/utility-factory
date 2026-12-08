import { readFileSync, writeFileSync } from "node:fs";

const [manifestPath, assetUrl, digest, registryPath = "registry.json"] = process.argv.slice(2);
if (!manifestPath || !assetUrl || !digest) {
  throw new Error("Usage: npm run update-registry -- <tool.json> <asset-url> <sha256> [registry.json]");
}

if (digest.length !== 64 || !/^[0-9a-f]+$/i.test(digest)) {
  throw new Error("Expected a SHA-256 checksum with 64 hexadecimal characters");
}

const manifest = JSON.parse(readFileSync(manifestPath, "utf8"));
const { name, version, description } = manifest;
const fields = [name, version, description];
if (!fields.every((value) => typeof value === "string" && value.trim().length > 0)) {
  throw new Error(`${manifestPath} requires name, version, and description`);
}

const install = {};
for (const key of ["installDirectory", "platform", "arch", "entryPoint", "runtime"]) {
  if (!Object.hasOwn(manifest, key)) continue;
  const value = manifest[key];
  if (typeof value !== "string" || !value || value !== value.trim()) {
    throw new Error(`${manifestPath} requires a non-empty string for ${key}`);
  }
  install[key] = value;
}

install.installDirectory ??= `.${name}`;
const isPathSegment = (value) => value && !/[<>:"/\\|?*\p{Cc}]/u.test(value) && !/[. ]$/.test(value);
if (!isPathSegment(install.installDirectory)) {
  throw new Error(`${manifestPath} requires a single folder name for installDirectory`);
}
if (install.entryPoint && !install.entryPoint.split("/").every(isPathSegment)) {
  throw new Error(`${manifestPath} requires a ZIP-relative file path for entryPoint`);
}

const url = new URL(assetUrl);
const assetPath = `/releases/download/${name}-v${version}/${name}.zip`;
if (url.protocol !== "https:" || !decodeURIComponent(url.pathname).endsWith(assetPath)) {
  throw new Error(`Expected an HTTPS release asset URL ending in ${assetPath}`);
}

const previous = readFileSync(registryPath, "utf8");
const registry = JSON.parse(previous);
if (!registry || typeof registry !== "object" || Array.isArray(registry)) {
  throw new Error(`${registryPath} must contain a JSON object`);
}

for (const [otherName, entry] of Object.entries(registry)) {
  if (otherName === name) continue;
  const otherDirectory = entry?.installDirectory ?? `.${otherName}`;
  if (typeof otherDirectory === "string" && otherDirectory.toLowerCase() === install.installDirectory.toLowerCase()) {
    throw new Error(`${manifestPath} installDirectory is already used by ${otherName}`);
  }
}

const updated = { ...registry, [name]: { version, description, url: assetUrl, sha256: digest.toLowerCase(), ...install } };
const newline = previous.includes("\r\n") ? "\r\n" : "\n";
const result = JSON.stringify(updated, null, 2).replaceAll("\n", newline) + newline;
if (result !== previous) {
  writeFileSync(registryPath, result);
}
