import { describe, expect, it, vi } from 'vitest';
import { requestStepUp, setStepUpPrompt } from './stepUp';

describe('requestStepUp', () => {
  it('rejects when no dialog is mounted', async () => {
    await expect(requestStepUp()).rejects.toThrow(/dialog/);
  });

  it('shares one prompt between concurrent requests, then asks again', async () => {
    let accept = () => {};
    const prompt = vi.fn(() => new Promise<void>((resolve) => { accept = resolve; }));
    const unregister = setStepUpPrompt(prompt);

    const first = requestStepUp();
    const second = requestStepUp();
    expect(prompt).toHaveBeenCalledTimes(1);
    accept();
    await Promise.all([first, second]);

    const third = requestStepUp();
    expect(prompt).toHaveBeenCalledTimes(2);
    accept();
    await third;
    unregister();
  });
});
