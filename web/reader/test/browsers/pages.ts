// The pages the walk-through opens: the markup of the real Razor files with their few values filled in, the scripts and
// the policy the server sends, all read from the sources, so a change there is what the browsers get here.
import { existsSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const repo = fileURLToPath(new URL("../../../", import.meta.url));
const web = path.join(repo, "src/VitalStream.Web");
const read = (file: string) => readFileSync(path.join(web, file), "utf8");

/** The Content-Security-Policy of SecurityHeadersMiddleware.cs, for a page without map tiles. */
export function contentSecurityPolicy(): string {
  const source = read("Security/SecurityHeadersMiddleware.cs");
  return ["BeforeImages", "OwnImages", "AfterImages"].map((name) => {
    const statement = new RegExp(`const string ${name} =([\\s\\S]*?);\\r?\\n`).exec(source)?.[1];
    if (!statement) throw new Error(`SecurityHeadersMiddleware.cs has no ${name}.`);
    return [...statement.matchAll(/"([^"]*)"/g)].map((m) => m[1]).join("");
  }).join("");
}

// Fills a Razor file's values in; anything of Razor left over means the file changed and this must follow.
function markup(source: string, values: Record<string, string>): string {
  let html = source.replace(/@\*[\s\S]*?\*@/g, "").replace(/\r?\n@code \{[\s\S]*$/, "").replace(/^@(?:using|inject|namespace) .*$/gm, "");
  for (const [name, value] of Object.entries(values)) html = html.replaceAll(name, () => value);
  const left = /@[\w(][^\s"]*|<\/?[A-Z]\w*/.exec(html);
  if (left) throw new Error(`The walk-through does not know the Razor part ${left[0]}.`);
  return html.trim();
}

function readerScript(): string {
  const { reader } = JSON.parse(read("wwwroot/reader/reader-assets.json"));
  return markup(read("Ui/Shared/ReaderScript.razor"), { "@Reader.Reader.Path": reader.path, "@Reader.Reader.Integrity": reader.integrity });
}

function layout(lock: "reader" | "closed", body: string): string {
  const main = `<header class="top" data-lock="${lock}"></header><main id="main">${body}</main>`;
  return markup(read("Ui/App.razor"), { "<HeadOutlet />": "<title>VitalStream</title>", "<Routes />": main });
}

export function dataPage(userId: string): string {
  const chart = markup(read("Ui/Shared/ChartExplorer.razor").replace(/@Bound\([^)]*\)/g, ""), { "@Type": "" });
  return layout("reader", markup(read("Ui/Shared/SealedData.razor").replace(/<ChartExplorer [^>]*\/>/, () => chart), {
    "@UserId": userId, "<BrowserApprovalPanel />": read("Ui/Shared/BrowserApprovalPanel.razor"), "<ReaderScript />": readerScript(),
  }));
}

export function sessionsPage(userId: string): string {
  const form = /<form [^\n]*data-sign-out[\s\S]*?<\/form>/.exec(read("Ui/Pages/Sessions.razor"))?.[0];
  if (!form) throw new Error("Sessions.razor has no sign-out form.");
  const html = markup(form, { "@Viewer.UserId": userId, '@formname="sign-out"': "", '@onsubmit="SignOutAsync"': "", "<AntiforgeryToken />": "" });
  return layout("reader", `${html}${readerScript()}<script type="module" src="/js/sealed/sign-out.js"></script>`);
}

/** What a page without a session shows: nothing but the closed header. */
export const signedOutPage = (): string => layout("closed", "<p>Signed out</p>");

const TYPES: Record<string, string> = { ".js": "text/javascript", ".css": "text/css" };

/** A file of wwwroot, or null. */
export function asset(name: string): { body: string; contentType: string } | null {
  const file = path.join(web, "wwwroot", path.normalize(name));
  const contentType = TYPES[path.extname(file)];
  return contentType && existsSync(file) ? { body: readFileSync(file, "utf8"), contentType } : null;
}
