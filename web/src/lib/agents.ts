import antigravityIcon from "@lobehub/icons-static-svg/icons/antigravity-color.svg?url";
import claudeCodeIcon from "@lobehub/icons-static-svg/icons/claudecode-color.svg?url";
import codexIcon from "@lobehub/icons-static-svg/icons/codex-color.svg?url";
import cursorIcon from "@lobehub/icons-static-svg/icons/cursor.svg?url";
import deepseekIcon from "@lobehub/icons-static-svg/icons/deepseek-color.svg?url";
import hermesIcon from "@lobehub/icons-static-svg/icons/hermesagent.svg?url";
import openCodeIcon from "@lobehub/icons-static-svg/icons/opencode.svg?url";
import piIcon from "@lobehub/icons-static-svg/icons/pi.svg?url";
import ompIcon from "../assets/agents/omp.svg?url";

export interface AgentIcon {
  readonly url: string;
  readonly monochrome: boolean;
}

export interface KnownAgent {
  readonly label: string;
  readonly icon: AgentIcon;
  readonly names: readonly string[];
}

export const KNOWN_AGENTS: readonly KnownAgent[] = [
  { label: "Claude Code", icon: { url: claudeCodeIcon, monochrome: false }, names: ["claude"] },
  { label: "Codex", icon: { url: codexIcon, monochrome: false }, names: ["codex"] },
  { label: "OpenCode", icon: { url: openCodeIcon, monochrome: true }, names: ["opencode"] },
  { label: "Pi", icon: { url: piIcon, monochrome: true }, names: ["pi"] },
  { label: "Oh My Pi", icon: { url: ompIcon, monochrome: false }, names: ["omp"] },
  { label: "Antigravity", icon: { url: antigravityIcon, monochrome: false }, names: ["agy", "antigravity"] },
  { label: "DeepSeek Harness", icon: { url: deepseekIcon, monochrome: false }, names: ["dsh", "deepseek"] },
  { label: "Hermes", icon: { url: hermesIcon, monochrome: true }, names: ["hermes"] },
  { label: "Cursor", icon: { url: cursorIcon, monochrome: true }, names: ["cursor"] },
];

export function goesBy(name: string, stem: string): boolean {
  return name === stem || name.startsWith(`${stem}-`);
}

export function knownAgentOf(name: string, known: readonly KnownAgent[] = KNOWN_AGENTS): KnownAgent | null {
  return known.find((agent) => agent.names.some((stem) => goesBy(name, stem))) ?? null;
}
