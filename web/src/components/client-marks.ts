// Each mark by its own path, so the build carries only these few files of the icon set.
import antigravity from "@lobehub/icons-static-svg/icons/antigravity-color.svg";
import claudeCode from "@lobehub/icons-static-svg/icons/claudecode-color.svg";
import codex from "@lobehub/icons-static-svg/icons/codex.svg";
import deepseek from "@lobehub/icons-static-svg/icons/deepseek-color.svg";
import hermes from "@lobehub/icons-static-svg/icons/hermesagent.svg";
import openCode from "@lobehub/icons-static-svg/icons/opencode.svg";
import pi from "@lobehub/icons-static-svg/icons/pi.svg";

export const marks: Record<string, string | undefined> = {
  claude: claudeCode,
  codex,
  opencode: openCode,
  pi,
  agy: antigravity,
  antigravity,
  dsh: deepseek,
  hermes,
};

/** Whether a client has a mark of its own; Oh My Pi's is drawn rather than taken from the icon set. */
export function hasClientIcon(client: string): boolean {
  return client === "omp" || marks[client] !== undefined;
}
