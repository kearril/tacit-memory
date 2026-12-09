import { render, screen } from "@testing-library/react";
import { createMemoryRouter, RouterProvider } from "react-router";
import { expect, test } from "vitest";
import { copy } from "../copy";
import { Prose } from "./prose";

function show(text: string, pages?: ReadonlyMap<string, string>) {
  const router = createMemoryRouter([{ path: "*", element: <Prose text={text} pages={pages} /> }]);
  return render(<RouterProvider router={router} />);
}

const pages = new Map([["cache", "Cache uses Valkey"]]);

test("a wikilink leads to its page, named by its label or else by the page's title", () => {
  show("See [[cache]] and [[cache|the cache page]].", pages);
  const links = screen.getAllByRole("link");
  expect(links.map((link) => [link.textContent, link.getAttribute("href")])).toEqual([
    ["Cache uses Valkey", "/memory/pages/cache"],
    ["the cache page", "/memory/pages/cache"],
  ]);
});

test("a wikilink to a page that does not exist is a dead end, not a link", () => {
  show("See [[gone]].", pages);
  expect(screen.queryByRole("link")).toBeNull();
  expect(screen.getByText("gone").getAttribute("title")).toBe(copy.memory.prose.missingPage("gone"));
});

test("a raw source leads to the conversation, at its lines", () => {
  show("- raw:box/claude/2026-11/s1#L40-52\n- raw:box/omp/2026-10/s2", pages);
  expect(screen.getAllByRole("link").map((link) => link.getAttribute("href"))).toEqual([
    "/memory/raw/box/claude/2026-11/s1?line=40&to=52",
    "/memory/raw/box/omp/2026-10/s2",
  ]);
});

test("nothing inside code is linked", () => {
  show("`[[cache]]` and\n\n```\nraw:box/claude/2026-11/s1\n```", pages);
  expect(screen.queryByRole("link")).toBeNull();
  expect(screen.getByText("[[cache]]")).toBeTruthy();
});

test("a wikilink is read as the service reads it: spaces around the name are dropped, and a name no page has is dead", () => {
  show("See [[ cache ]] and [[Cache]].", pages);
  expect(screen.getByRole("link").getAttribute("href")).toBe("/memory/pages/cache");
  expect(screen.getByText("Cache").getAttribute("title")).toBe(copy.memory.prose.missingPage("Cache"));
});
