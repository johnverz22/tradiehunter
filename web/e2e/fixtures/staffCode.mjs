// Reads the emailed staff sign-in code from the dev MailHog.
const MAILHOG = (process.env.MAILHOG_URL ?? 'http://localhost:8025').replace(/\/+$/, '');

async function newest(email) {
  const res = await fetch(`${MAILHOG}/api/v2/search?kind=to&query=${encodeURIComponent(email)}&limit=50`, {
    signal: AbortSignal.timeout(10_000),
  });
  const items = (await res.json()).items ?? [];
  return items.find((m) => /staff sign-in code/i.test(m.Content?.Headers?.Subject?.[0] ?? ''));
}

function codeIn(raw) {
  // The plain-text part has the code on a line of its own, possibly quoted-printable or base64.
  const parts = [raw.replace(/=\r?\n/g, '')];
  for (const block of raw.match(/(?:^[A-Za-z0-9+/=]{20,}\r?\n)+/gm) ?? []) {
    parts.push(Buffer.from(block, 'base64').toString('utf8'));
  }
  return parts.join('\n').match(/^\s*(\d{6})\s*$/m)?.[1];
}

/** Call before submitting the password; pass the result to `waitForStaffCode`. */
export async function lastStaffMailId(email) {
  return (await newest(email))?.ID;
}

/** The code from the first staff sign-in email newer than `previousId`. */
export async function waitForStaffCode(email, previousId, timeoutMs = 20_000) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const mail = await newest(email);
    const code = mail && mail.ID !== previousId ? codeIn(mail.Raw.Data) : undefined;
    if (code) return code;
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`no staff sign-in code for ${email} in MailHog`);
}
