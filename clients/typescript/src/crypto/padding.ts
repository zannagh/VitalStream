export const BUCKET = 64;

/** The payload without its padding (0x80 then zeros to a multiple of 64), or null when it is not exactly that. */
export function removePadding(padded: Uint8Array): Uint8Array | null {
  if (padded.length === 0 || padded.length % BUCKET !== 0) return null;
  const marker = padded.lastIndexOf(0x80);
  if (marker < padded.length - BUCKET) return null;
  for (let i = marker + 1; i < padded.length; i++) if (padded[i] !== 0) return null;
  return padded.slice(0, marker);
}
