// The one Trusted Types policy of the site, "vs-reader": it turns exactly the reader Worker's URL into a script URL and
// refuses everything else. The CSP allows no other policy, and requires one for every script sink.

interface ScriptUrlPolicy {
  createScriptURL(input: string): unknown;
}

interface TrustedTypesFactory {
  createPolicy(name: string, rules: { createScriptURL: (input: string) => string }): ScriptUrlPolicy;
}

let policy: ScriptUrlPolicy | null = null;

/** The Worker URL as the browser's script sinks accept it: a TrustedScriptURL where Trusted Types exist. */
export function workerScriptUrl(url: string): string | URL {
  const factory = (globalThis as { trustedTypes?: TrustedTypesFactory }).trustedTypes;
  if (!factory) return url;
  policy ??= factory.createPolicy("vs-reader", {
    createScriptURL: (input) => {
      if (input !== url) throw new TypeError("Only the reader Worker may be loaded.");
      return input;
    },
  });
  return policy.createScriptURL(url) as URL;
}
