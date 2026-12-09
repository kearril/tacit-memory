import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { existsSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import license from "rollup-plugin-license";
import type { Plugin } from "vite";
import { defineConfig } from "vitest/config";
import { UI_BASE } from "./src/lib/routes.ts";

// The port of the service the dev server forwards /api to, on 127.0.0.1. There is no default: a development page must
// never reach the service that holds real memory by accident, so the port of a throwaway instance is named each time.
const servicePort = process.env.TACIT_SERVICE_PORT;

// Host names, beside localhost and IP addresses, that other devices may reach the dev server by, such as a machine's
// LAN or MagicDNS name: comma-separated, kept out of the repository in each developer's own environment.
const devHosts = (process.env.TACIT_DEV_HOSTS ?? "")
  .split(",")
  .map((host) => host.trim())
  .filter(Boolean);

// Packages that reach the build through a CSS @import, which the license plugin does not see: the font files, and the
// base styles Tailwind writes into the stylesheet.
const CSS_PACKAGES = [
  "@fontsource/ibm-plex-sans",
  "@fontsource/ibm-plex-mono",
  "@fontsource/newsreader",
  "lxgw-wenkai-screen-webfont",
  "@fontsource/noto-serif-sc",
  "@fontsource/long-cang",
  "tailwindcss",
];

function cssPackage(name: string) {
  const folder = fileURLToPath(new URL(`./node_modules/${name}/`, import.meta.url));
  const manifest = JSON.parse(readFileSync(`${folder}package.json`, "utf-8")) as {
    version: string;
    license: string;
    homepage?: string;
  };
  const oflPath = `${folder}OFL.txt`;
  const hasOfl = existsSync(oflPath);
  const licenseText = hasOfl
    ? `${readFileSync(`${folder}LICENSE`, "utf-8")}\n\n---\n\n${readFileSync(oflPath, "utf-8")}`
    : readFileSync(`${folder}LICENSE`, "utf-8");
  return {
    name,
    version: manifest.version,
    license: hasOfl && manifest.license !== "OFL-1.1" ? `${manifest.license} AND OFL-1.1` : manifest.license,
    homepage: manifest.homepage ?? null,
    licenseText,
    noticeText: null,
  };
}

// Packages published without their license file, with the text from their repository kept here instead.
const LICENSE_FILES: Record<string, string> = {
  "@lobehub/icons-static-svg": "third-party/lobe-icons.LICENSE",
};

function licenseTextOf(name: string, found: string | null) {
  const file = LICENSE_FILES[name];
  return found ?? (file ? readFileSync(fileURLToPath(new URL(`./${file}`, import.meta.url)), "utf-8") : null);
}

// The packages that end up in the build, with their license texts, for the release's third-party notices. Written beside
// dist rather than inside it, so the service does not serve it as part of the interface.
const thirdParty = license({
  thirdParty: {
    allow: {
      test: "(MIT OR Apache-2.0 OR ISC OR BSD-2-Clause OR BSD-3-Clause OR 0BSD OR OFL-1.1)",
      failOnUnlicensed: true,
      failOnViolation: true,
    },
    output: {
      file: fileURLToPath(new URL("./licenses/third-party.json", import.meta.url)),
      template: (dependencies) =>
        JSON.stringify(
          [
            ...dependencies.map((dependency) => ({
              name: dependency.name,
              version: dependency.version,
              license: dependency.license,
              homepage: dependency.homepage,
              licenseText: licenseTextOf(dependency.name ?? "", dependency.licenseText),
              noticeText: dependency.noticeText,
            })),
            ...CSS_PACKAGES.map(cssPackage),
          ],
          null,
          2,
        ),
    },
  },
});

// The font packages offer every slice as WOFF2 and, for browsers older than any this interface supports, as WOFF too.
// Dropping the WOFF sources keeps those copies out of the build, where they would double the size of the release.
const woff2Only: Plugin = {
  name: "tacit-woff2-only",
  enforce: "pre",
  transform(code, id) {
    if (!/[\\/]@fontsource[\\/].+\.css$/.test(id)) {
      return null;
    }
    return code.replace(/,\s*url\([^)]+\.woff\)\s*format\('woff'\)/g, "");
  },
};

export default defineConfig(({ command }) => {
  if (command === "serve" && !process.env.VITEST && !servicePort) {
    throw new Error(
      "Set TACIT_SERVICE_PORT to the port of a development TacitMemory instance, for example " +
        "`TACIT_SERVICE_PORT=18990 bun run dev`. See docs/development.md for starting one with its own TACIT_HOME.",
    );
  }
  return {
    base: `${UI_BASE}/`,
    plugins: [woff2Only, react(), tailwindcss(), thirdParty],
    server: {
      allowedHosts: devHosts,
      proxy: {
        "/api": {
          target: `http://127.0.0.1:${servicePort}`,
          // The service refuses Host names other than loopback names, so the Host header is the target's.
          changeOrigin: true,
          // The service refuses any request that carries an Origin header which is not its own, and the dev page's Origin is not.
          configure: (proxy) => {
            proxy.on("proxyReq", (proxyReq) => {
              proxyReq.removeHeader("origin");
            });
          },
        },
      },
    },
    test: {
      projects: [
        {
          extends: true,
          test: { name: "unit", environment: "node", include: ["src/**/*.test.ts"], setupFiles: ["src/test-setup.ts"] },
        },
        {
          extends: true,
          test: {
            name: "dom",
            environment: "jsdom",
            include: ["src/**/*.test.tsx"],
            setupFiles: ["src/test-dom-setup.ts"],
          },
        },
      ],
    },
  };
});
