import { readFileSync, writeFileSync } from "node:fs";

const [manifestPath, assetUrl, registryPath = "registry.json"] = process.argv.slice(2);
if (!manifestPath || !assetUrl) {
  throw new Error("Usage: npm run update-registry -- <package.json> <asset-url> [registry.json]");
}

const { name, version, description } = JSON.parse(readFileSync(manifestPath, "utf8"));
const fields = [name, version, description];
if (!fields.every((value) => typeof value === "string" && value.trim().length > 0)) {
  throw new Error(`${manifestPath} requires name, version, and description`);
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

const updated = { ...registry, [name]: { version, description, url: assetUrl } };
const newline = previous.includes("\r\n") ? "\r\n" : "\n";
const result = JSON.stringify(updated, null, 2).replaceAll("\n", newline) + newline;
if (result !== previous) {
  writeFileSync(registryPath, result);
}
