import { describe, expect, it } from 'vitest';
import { safeHref } from './safeHref';

describe('safeHref', () => {
  it('keeps absolute http and https URLs unchanged', () => {
    const signed = 'https://files.example.com/a.pdf?sig=a%2Fb';
    expect(safeHref(signed)).toBe(signed);
    expect(safeHref('http://localhost:10000/a.jpg')).toBe('http://localhost:10000/a.jpg');
  });

  it.each([
    'javascript:alert(1)',
    ' JavaScript:alert(1)',
    'java\tscript:alert(1)',
    'data:text/html,<script>alert(1)</script>',
    'vbscript:x',
    '/relative/path',
    '//evil.example.com',
    '',
  ])('refuses %j', (url) => {
    expect(safeHref(url)).toBeUndefined();
  });

  it('refuses missing values', () => {
    expect(safeHref(null)).toBeUndefined();
    expect(safeHref(undefined)).toBeUndefined();
  });
});
