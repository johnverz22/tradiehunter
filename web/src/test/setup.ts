// vitest's jsdom environment does not expose localStorage/sessionStorage here
// (the jsdom getter returns undefined). The admin console keeps the theme and
// the idle-logout clock in web storage, so install an in-memory Storage when
// the environment did not provide one. Real browsers are unaffected.
class MemoryStorage implements Storage {
  private map = new Map<string, string>();

  get length(): number {
    return this.map.size;
  }

  clear(): void {
    this.map.clear();
  }

  getItem(key: string): string | null {
    return this.map.get(key) ?? null;
  }

  key(index: number): string | null {
    return [...this.map.keys()][index] ?? null;
  }

  removeItem(key: string): void {
    this.map.delete(key);
  }

  setItem(key: string, value: string): void {
    this.map.set(key, String(value));
  }
}

const g = globalThis as Record<string, unknown>;
const w = g.window as Record<string, unknown> | undefined;

for (const name of ['localStorage', 'sessionStorage'] as const) {
  if (g[name] !== undefined) continue;
  const store = new MemoryStorage();
  const descriptor: PropertyDescriptor = { value: store, configurable: true, writable: true };
  Object.defineProperty(g, name, descriptor);
  if (w && w !== g) {
    try {
      Object.defineProperty(w, name, descriptor);
    } catch {
      // jsdom's own accessor may be non-configurable; bare `localStorage` still resolves.
    }
  }
}
