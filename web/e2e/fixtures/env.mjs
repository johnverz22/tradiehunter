/** E2E accounts come from the environment only; see docs/TESTING.md. */
export function requireEnv(name) {
  const value = process.env[name];
  if (!value) throw new Error(`Set ${name} to run this (see docs/TESTING.md)`);
  return value;
}
