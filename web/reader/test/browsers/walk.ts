// The walks: approving a browser and reading in it, as an owner does, each step in the order it happens.
import assert from "node:assert/strict";
import type { BrowserContext, Page } from "playwright-core";
import { fingerprintWords } from "../../../../clients/typescript/src/crypto/receiverWords.js";
import { USER } from "../fixtures.js";
import { FakeServer, ORIGIN } from "./fakeServer.js";
import { keptAs, plantBrowserKey, plantOldRecord, refuseKeys } from "./inPage.js";
import { madePhone, type Phone, vectorPhone } from "./phone.js";

/** One browser profile: open() starts the browser on it, again after the last one was closed. */
export interface Profile {
  open(): Promise<BrowserContext>;
}

export type Step = (name: string, run: () => Promise<string | void>) => Promise<void>;

const part = (page: Page, name: string) => page.locator(`[data-approval="${name}"]`);
const rows = (page: Page) => page.locator('[data-part="sealed-rows"]');

// A browser on the profile with the fake server behind it. Any script error or refusal by the page's policy fails the walk.
async function browse(profile: Profile, server: FakeServer) {
  const context = await profile.open();
  const problems: string[] = [];
  context.on("page", (page) => {
    page.on("pageerror", (error) => problems.push(`${error.name}: ${error.message}`));
    page.on("console", (message) => {
      if (message.type() === "error") problems.push(message.text());
    });
  });
  await server.serve(context);
  const visit = async (path = "/data") => {
    const page = await context.newPage();
    await page.goto(ORIGIN + path);
    return page;
  };
  return { context, visit, noProblems: () => assert.deepEqual(problems, []) };
}

type Tab = Awaited<ReturnType<typeof browse>>;

async function until(holds: () => boolean, what: string): Promise<void> {
  for (let i = 0; i < 300; i++) {
    if (holds()) return;
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  assert.fail(`Waited 30 s for ${what}.`);
}

async function showsData(page: Page, server: FakeServer): Promise<void> {
  await rows(page).getByText(`${server.value.toLocaleString("en-US")} count`).or(rows(page).getByText(`${server.value} count`)).first().waitFor();
  await page.locator('[data-explorer] [data-part="chart"]').waitFor();
}

async function getsCode(page: Page, server: FakeServer): Promise<void> {
  await part(page, "start").click();
  await part(page, "code").waitFor();
  assert.ok(server.request);
  assert.equal(await part(page, "words").textContent(), fingerprintWords("browser-reader", server.request.publicKey).join(" "));
  assert.ok(await part(page, "qr").evaluate((canvas) => (canvas as HTMLCanvasElement).width) > 0, "The QR code was not drawn.");
}

async function codeStays(page: Page, server: FakeServer): Promise<string> {
  const before = server.polls;
  await until(() => server.polls >= before + 3, "the page to ask for the request's state three times");
  assert.ok(await part(page, "code").isVisible(), `The code went away: ${await part(page, "status").textContent()}`);
  return `the key is kept ${await keptAs(page, USER)}`;
}

async function lockAndReload(tab: Tab, page: Page, server: FakeServer): Promise<void> {
  server.signedIn = false;
  const second = await tab.visit();
  await page.getByText("Your data was closed in this browser.").waitFor();
  assert.equal(await rows(page).locator("tr").count(), 0);
  await second.close();
  server.signedIn = true;
  await page.reload();
  await showsData(page, server);
}

async function signOut(tab: Tab, page: Page, server: FakeServer, grantId: string): Promise<void> {
  const sessions = await tab.visit("/sessions");
  await sessions.waitForFunction(() => (document.querySelector('[name="ReaderGrant"]') as HTMLInputElement).value !== "");
  await sessions.getByRole("button", { name: "Sign out" }).click();
  await page.getByText("Your data was closed in this browser.").waitFor();
  await sessions.waitForFunction(() => !document.cookie.includes("vs_reader_forget"));
  assert.equal(server.signedOutGrant, grantId);
  assert.equal(await keptAs(sessions, USER), "none");
  server.signedIn = true;
  await page.reload();
  await part(page, "start").waitFor();
}

/** From the button to the data, a reload, a restarted browser, a lock from another tab, and the sign-out. */
export async function wholeWalk(profile: Profile, step: Step): Promise<void> {
  const server = new FakeServer(madePhone());
  let grantId = "";
  let tab = await browse(profile, server);
  let page = await tab.visit();
  await step("a code is shown", () => getsCode(page, server));
  await step("the code stays while the phone has not answered", () => codeStays(page, server));
  await step("the phone approves, and the page shows the data", async () => {
    grantId = server.approve();
    await showsData(page, server);
    assert.equal(await part(page, "status").textContent(), "This browser is approved.");
  });
  await step("a reload shows the data", async () => {
    await page.reload();
    await showsData(page, server);
  });
  await step("a restarted browser shows the data", async () => {
    tab.noProblems();
    await tab.context.close();
    tab = await browse(profile, server);
    page = await tab.visit();
    await showsData(page, server);
  });
  await step("a second tab that comes up locked closes the data here, and a reload opens it again", () => lockAndReload(tab, page, server));
  await step("a sign-out names the grant, closes the data in the other tab and forgets the key", () => signOut(tab, page, server, grantId));
  tab.noProblems();
  await tab.context.close();
}

/** The approval the phone's own code made, opened by the browser it was made for. */
export async function vectorWalk(profile: Profile, step: Step): Promise<void> {
  const phone: Phone = vectorPhone();
  const server = new FakeServer(phone);
  const tab = await browse(profile, server);
  await plantBrowserKey(tab.context, phone.fixed!);
  const page = await tab.visit();
  await step("the approval made by the phone's code opens the data, also after a reload", async () => {
    await getsCode(page, server);
    assert.deepEqual(server.request?.publicKey, phone.fixed?.publicKey);
    server.approve();
    await showsData(page, server);
    await page.reload();
    await showsData(page, server);
  });
  tab.noProblems();
  await tab.context.close();
}

/** What an earlier version left behind, and a browser that stores no key. */
export async function leftoverWalk(profile: Profile, step: Step): Promise<void> {
  const server = new FakeServer(madePhone());
  const tab = await browse(profile, server);
  const page = await tab.visit();
  await step("the page's policy is in force", async () => {
    const refused = await page.evaluate(() => {
      try {
        document.createElement("div").innerHTML = "<b></b>";
        return "nothing";
      } catch (error) {
        return (error as Error).name;
      }
    });
    assert.equal(refused, "TypeError");
  });
  await step("a request stored by an earlier version does not block a new one", async () => {
    await part(page, "start").waitFor();
    await plantOldRecord(page, USER);
    const left = await keptAs(page, USER);
    await page.reload();
    // Where the old record is still readable, the server no longer knows its request, and says so.
    if (left !== "null") await page.getByText("This code has ended.").waitFor();
    await getsCode(page, server);
    await codeStays(page, server);
    return `the old record reads as ${left}`;
  });
  await tab.context.close();
}

export async function keylessWalk(profile: Profile, step: Step): Promise<void> {
  const server = new FakeServer(madePhone());
  const tab = await browse(profile, server);
  await refuseKeys(tab.context);
  const page = await tab.visit();
  await step("a browser that stores no key says so, before any code or request", async () => {
    await part(page, "start").click();
    await page.getByText("This browser cannot keep the approval.").waitFor();
    assert.deepEqual([server.requests, await part(page, "code").isVisible()], [0, false]);
  });
  tab.noProblems();
  await tab.context.close();
}
