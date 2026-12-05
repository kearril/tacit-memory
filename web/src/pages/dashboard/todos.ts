import type { PromptName } from "../../api/prompts";
import type { BindingProblem, StatusReport } from "../../api/status";
import { BACKUPS_ANCHOR, dashboardPathOf, promptPathOf, settingsPathOf } from "../../lib/routes";

export type Todo =
  | { readonly kind: "modelsUnconfigured"; readonly roles: readonly string[] }
  | { readonly kind: "noBindings" }
  | { readonly kind: "bindingProblem"; readonly client: string; readonly problem: BindingProblem }
  | { readonly kind: "promptProblem"; readonly name: PromptName; readonly problem: string }
  | { readonly kind: "extraListenerFailed"; readonly address: string; readonly reason: string }
  | { readonly kind: "cloudBackupFailed"; readonly at: string; readonly error: string | null };

export function todosOf(report: StatusReport): Todo[] {
  const todos: Todo[] = [];

  const unconfigured = (report.models?.items ?? []).filter((model) => model.state === "unconfigured");
  if (unconfigured.length > 0) {
    todos.push({ kind: "modelsUnconfigured", roles: unconfigured.map((model) => model.role) });
  }

  const bindings = report.bindings?.items;
  if (bindings !== undefined && bindings.length === 0) {
    todos.push({ kind: "noBindings" });
  }
  for (const binding of bindings ?? []) {
    if (binding.problem !== null) {
      todos.push({ kind: "bindingProblem", client: binding.client, problem: binding.problem });
    }
  }

  for (const prompt of report.prompts?.items ?? []) {
    todos.push({ kind: "promptProblem", name: prompt.name, problem: prompt.problem });
  }

  const extra = report.service?.extraListener;
  if (extra?.failureReason != null) {
    todos.push({ kind: "extraListenerFailed", address: extra.address, reason: extra.failureReason });
  }

  const cloud = report.backups?.lastRemote;
  if (cloud != null && !cloud.succeeded) {
    todos.push({ kind: "cloudBackupFailed", at: cloud.at, error: cloud.error });
  }

  return todos;
}

export function targetOf(todo: Todo): string {
  switch (todo.kind) {
    case "modelsUnconfigured":
      return settingsPathOf("models");
    case "noBindings":
    case "bindingProblem":
      return settingsPathOf("bindings");
    case "promptProblem":
      return promptPathOf(todo.name);
    case "extraListenerFailed":
      return settingsPathOf("access");
    case "cloudBackupFailed":
      return dashboardPathOf(BACKUPS_ANCHOR);
  }
}
