import { execFileSync } from "node:child_process";

const [before, after] = process.argv.slice(2);
const commitSha = /^[0-9a-f]{40}$/;
if (!commitSha.test(before ?? "") || !commitSha.test(after ?? "")) {
  throw new Error("Usage: node scripts/detect-releases.mjs <before-sha> <after-sha>");
}

const git = (...args) => execFileSync("git", args, { encoding: "utf8" });
const initialPush = before === "0".repeat(40);
const records = initialPush
  ? git("ls-tree", "-r", "--name-only", "-z", after, "--", "tools/")
      .split("\0").filter(Boolean).flatMap((path) => ["A", path])
  : git("diff", "--name-status", "-z", "--no-renames", "--diff-filter=AMT",
      before, after, "--", ":(glob)tools/*/tool.json").split("\0").filter(Boolean);

const readManifest = (commit, path) => JSON.parse(git("show", `${commit}:${path}`));
const builds = ["npm", "python", "cmake", "dotnet"];
const runners = ["ubuntu-latest", "windows-latest", "macos-latest"];
const releases = [];
for (let i = 0; i < records.length; i += 2) {
  const [status, path] = [records[i], records[i + 1]];
  const match = /^tools\/([^/]+)\/tool\.json$/.exec(path);
  if (!match) continue;

  const { version, build, runner = "ubuntu-latest" } = readManifest(after, path);
  if (status !== "A" && version === readManifest(before, path).version) continue;

  if (!builds.includes(build)) {
    throw new Error(`Unsupported build in ${path}. Expected one of: ${builds.join(", ")}`);
  }
  if (!runners.includes(runner)) {
    throw new Error(`Unsupported runner in ${path}. Expected one of: ${runners.join(", ")}`);
  }
  releases.push({ tool: match[1], version: typeof version === "string" ? version : "", build, runner });
}

console.log(JSON.stringify(releases));
