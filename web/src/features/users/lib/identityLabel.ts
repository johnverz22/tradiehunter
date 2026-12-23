/** P14: a badge follows how identity was checked, not the current setting. */
export const identityLabel = (u: { isVerified: boolean; verificationSource?: string | null }): string =>
  !u.isVerified ? 'Unverified' : u.verificationSource === 'Auto' ? 'Not yet checked' : 'Verified';
