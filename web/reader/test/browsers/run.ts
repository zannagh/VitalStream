// Runs the walks in headless Chromium and WebKit, each on a new profile on disk, and prints a line per step. An engine
// that is not installed is skipped and named; a failed walk ends the run with exit code 1. See docs/web-reading.md.
import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { type BrowserType, chromium, webkit } from "playwright-core";
import { keylessWalk, leftoverWalk, type Profile, type Step, vectorWalk, wholeWalk } from "./walk.js";

const TIMEOUT_MS = 30_000;

async function installed(engine: BrowserType): Promise<string | null> {
  try {
    const browser = await engine.launch({ headless: true });
    const version = browser.version();
    await browser.close();
    return version;
  } catch (error) {
    if (error instanceof Error && error.message.includes("Executable doesn't exist")) return null;
    throw error;
  }
}

async function walk(engine: BrowserType, run: (profile: Profile, step: Step) => Promise<void>): Promise<boolean> {
  const folder = await mkdtemp(path.join(tmpdir(), "vs-reader-walk-"));
  const opened: { close(): Promise<void> }[] = [];
  let current = "opening the page";
  const step: Step = async (name, act) => {
    current = name;
    const note = await act();
    console.log(`  ok      ${name}${note ? ` (${note})` : ""}`);
  };
  try {
    await run({
      async open() {
        const context = await engine.launchPersistentContext(folder, { headless: true });
        opened.push(context);
        context.setDefaultTimeout(TIMEOUT_MS);
        return context;
      },
    }, step);
    return true;
  } catch (error) {
    console.log(`  FAILED  ${current}\n${error instanceof Error ? error.stack : String(error)}`);
    return false;
  } finally {
    for (const context of opened) await context.close().catch(() => undefined);
    await rm(folder, { recursive: true, force: true });
  }
}

let failed = false;
for (const engine of [chromium, webkit]) {
  const version = await installed(engine);
  if (version === null) {
    console.log(`${engine.name()}: SKIPPED, not installed. "npx playwright-core install chromium webkit" installs both.`);
    continue;
  }
  console.log(`${engine.name()} ${version}`);
  for (const run of [wholeWalk, vectorWalk, leftoverWalk, keylessWalk]) {
    if (!await walk(engine, run)) failed = true;
  }
}
process.exitCode = failed ? 1 : 0;
