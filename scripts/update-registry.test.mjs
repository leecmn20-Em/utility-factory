import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtempDisposableSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

test("registry update records the release digest and projects installation metadata", () => {
  using directory = mkdtempDisposableSync(join(tmpdir(), "utility-registry-"));
  const manifest = join(directory.path, "tool.json");
  const registry = join(directory.path, "registry.json");
  const script = fileURLToPath(new URL("./update-registry.mjs", import.meta.url));
  const url = "https://example.org/releases/download/example-v1.0.0/example.zip";
  const sha256 = "0123456789abcdef".repeat(4);
  const other = { version: "2.0.0", description: "Another tool", installDirectory: ".another-tool" };
  const tool = { name: "example", version: "1.0.0", description: "An example tool", build: "dotnet", runner: "windows-latest" };
  const install = { installDirectory: ".example-editor", platform: "win32", arch: "x64",
    entryPoint: "app/editor.exe", runtime: ".NET Desktop Runtime (x64)" };
  const run = (data, digest = sha256) => {
    writeFileSync(manifest, JSON.stringify(data));
    return spawnSync(process.execPath, [script, manifest, url, digest, registry], { encoding: "utf8" });
  };

  writeFileSync(registry, JSON.stringify({ "another-tool": other }));
  const saved = run({ ...tool, ...install }, sha256.toUpperCase());
  assert.equal(saved.status, 0, saved.stderr);
  assert.deepEqual(JSON.parse(readFileSync(registry, "utf8")), {
    "another-tool": other,
    example: { version: tool.version, description: tool.description, url, sha256, ...install },
  });

  const defaulted = run(tool);
  assert.equal(defaulted.status, 0, defaulted.stderr);
  const after = readFileSync(registry, "utf8");
  assert.deepEqual(JSON.parse(after).example,
    { version: tool.version, description: tool.description, url, sha256, installDirectory: ".example" });

  for (const [data, digest, error] of [
    [tool, `sha256:${sha256}`, /SHA-256/],
    [{ ...tool, installDirectory: "../example" }, sha256, /installDirectory/],
    [{ ...tool, installDirectory: ".ANOTHER-TOOL" }, sha256, /installDirectory/],
    [{ ...tool, entryPoint: "app/../editor.exe" }, sha256, /entryPoint/],
    [{ ...tool, runtime: {} }, sha256, /runtime/],
  ]) {
    const rejected = run(data, digest);
    assert.notEqual(rejected.status, 0);
    assert.match(rejected.stderr, error);
    assert.equal(readFileSync(registry, "utf8"), after);
  }
});
