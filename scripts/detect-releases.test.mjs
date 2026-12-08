import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdirSync, mkdtempDisposableSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

test("release detection follows tool.json versions and selects the build runner", (t) => {
  const repo = mkdtempDisposableSync(join(tmpdir(), "utility-release-"));
  t.after(() => repo.remove());
  const git = (...args) => execFileSync("git", args, { cwd: repo.path, encoding: "utf8" }).trim();
  const detectScript = fileURLToPath(new URL("./detect-releases.mjs", import.meta.url));
  const detect = (before, after) => JSON.parse(execFileSync(process.execPath,
    [detectScript, before, after], { cwd: repo.path, encoding: "utf8", stdio: "pipe" }));
  const commit = () => {
    git("add", ".");
    git("-c", "user.name=Utility Test", "-c", "user.email=test@example.com",
      "commit", "-qm", "Update tool fixtures");
    return git("rev-parse", "HEAD");
  };
  const writeManifest = (tool, filename, data) => {
    const directory = join(repo.path, "tools", tool);
    mkdirSync(directory, { recursive: true });
    writeFileSync(join(directory, filename), JSON.stringify(data));
  };

  git("init", "-q");
  writeManifest("hello", "package.json", { version: "1.0.0" });
  const before = commit();
  const hello = { name: "hello", version: "1.0.0", description: "Web tool", build: "npm" };
  const convert = { name: "convert", version: "1.0.0", description: "C tool",
    build: "cmake", runner: "windows-latest" };
  const bom = { name: "bom-editor", version: "0.1.0", description: "BOM editor",
    build: "dotnet", runner: "windows-latest" };
  writeManifest("hello", "tool.json", hello);
  writeManifest("convert", "tool.json", convert);
  writeManifest("bom-editor", "tool.json", bom);
  const added = commit();
  const expected = [
    { tool: "bom-editor", version: "0.1.0", build: "dotnet", runner: "windows-latest" },
    { tool: "convert", version: "1.0.0", build: "cmake", runner: "windows-latest" },
    { tool: "hello", version: "1.0.0", build: "npm", runner: "ubuntu-latest" },
  ];
  assert.deepEqual(detect(before, added), expected);
  assert.deepEqual(detect("0".repeat(40), added), expected);

  writeManifest("hello", "package.json", { version: "2.0.0" });
  writeManifest("convert", "tool.json", { ...convert, description: "Updated description" });
  const metadataOnly = commit();
  assert.deepEqual(detect(added, metadataOnly), []);

  const report = { name: "report", version: "1.1.0", description: "Python tool", build: "python" };
  writeManifest("report", "tool.json", report);
  writeManifest("convert", "tool.json", { ...convert, version: "2.0.0" });
  const updated = commit();
  assert.deepEqual(detect(metadataOnly, updated), [
    { tool: "convert", version: "2.0.0", build: "cmake", runner: "windows-latest" },
    { tool: "report", version: "1.1.0", build: "python", runner: "ubuntu-latest" },
  ]);

  writeManifest("report", "tool.json", { ...report, version: "2.0.0", runner: "self-hosted" });
  assert.throws(() => detect(updated, commit()), /Unsupported runner/);
});
