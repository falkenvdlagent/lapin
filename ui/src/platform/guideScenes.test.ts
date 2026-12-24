/**
 * The user guide's scenes (scripts/user-docs/scenes.mjs) run only with `pnpm docs:user`, which no check runs. A scene pasted
 * inside another scene's `run` left the file unparseable, so no page of the guide could be rebuilt.
 */
import { expect, it } from 'vitest';
// @ts-expect-error a plain script, run by scripts/user-docs/run.mjs
import { scenes } from '../../../scripts/user-docs/scenes.mjs';

it("the user guide's scenes load, each with its own id and run", () => {
  const list = scenes as { id: string; run: unknown }[];
  expect(list.length).toBeGreaterThan(0);
  expect(list.filter((s) => typeof s.run !== 'function').map((s) => s.id)).toEqual([]);
  expect(list.map((s) => s.id).filter((id, i, ids) => ids.indexOf(id) !== i)).toEqual([]);
});
