import type { RecallTraceRequest } from "../../api/memory";
import type { SearchFields } from "../../lib/routes";

export function requestOf(fields: SearchFields): RecallTraceRequest {
  const text = (value: string) => (value.trim() === "" ? null : value.trim());
  const number = (value: string) => (value.trim() === "" ? null : Number(value));
  return {
    query: fields.query,
    workstream: text(fields.workstream),
    from: text(fields.from),
    to: text(fields.to),
    kind: text(fields.kind),
    minRerankScore: number(fields.minRerankScore),
    topK: number(fields.topK),
    candidates: number(fields.candidates),
  };
}
