import { readFileSync } from "node:fs";
import type { Plugin } from "vite";

// The app's version (package.json, kept in step with the repository's VERSION file by scripts/release.py) and the
// commit it was built from. Written to dist/version.json, which the server's /healthz reads, and available in the
// code as __APP_VERSION__ and __APP_COMMIT__.
export function appVersion(): Plugin {
  const version: string = JSON.parse(readFileSync(new URL("./package.json", import.meta.url), "utf8")).version;
  const commit = (process.env.GIT_COMMIT || process.env.CI_COMMIT_SHA || process.env.GITHUB_SHA || process.env.RAILWAY_GIT_COMMIT_SHA || "").slice(0, 12);
  return {
    name: "app-version",
    config: () => ({ define: { __APP_VERSION__: JSON.stringify(version), __APP_COMMIT__: JSON.stringify(commit) } }),
    generateBundle() {
      this.emitFile({ type: "asset", fileName: "version.json", source: JSON.stringify({ version, commit, built: new Date().toISOString() }) + "\n" });
    },
  };
}
