import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { expect, test } from "vitest";
import { copy } from "../../copy";
import { dayPath } from "../../lib/routes";
import { History } from "./History";

const text = copy.today.history;
const today = "2026-12-09";

function draw(selected: string, counts = new Map<string, number>()) {
  return render(
    <MemoryRouter>
      <History today={today} selected={selected} counts={counts} />
    </MemoryRouter>,
  );
}

test("the heatmap's ring and the list's mark follow the selected day, not today", () => {
  const { container } = draw("2026-12-05");

  const ringed = container.querySelectorAll("[data-current]");
  expect(ringed).toHaveLength(1);
  expect(ringed[0]?.getAttribute("href")).toBe(dayPath("2026-12-05"));
  expect(screen.getByRole("link", { current: "page" }).getAttribute("href")).toBe(dayPath("2026-12-05"));
});

test("pointing at a square shows its day and count in our own hint", async () => {
  const { container } = draw(today, new Map([["2026-12-08", 3]]));
  const square = container.querySelector(`[aria-hidden] a[href="${dayPath("2026-12-08")}"]`);
  expect(square).not.toBeNull();

  await userEvent.hover(square!);
  expect(container.textContent).toContain(text.sessionsLabel(text.yesterday, 3));

  await userEvent.unhover(square!.parentElement!);
  expect(container.textContent).not.toContain(text.sessionsLabel(text.yesterday, 3));
});

test("today date line uses spaced Chinese date and short weekday", () => {
  expect(copy.today.dateLine(new Date(2026, 11, 10))).toBe("2026 年 12 月 10 日 · 周四");
});
