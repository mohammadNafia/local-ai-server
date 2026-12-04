/** The paired device's credential, kept in this browser's localStorage (origin-scoped: other sites cannot read it). */
export type DeviceSession = { token: string; deviceId: string; deviceName: string; serverName: string; hostId?: string | null };

const KEY = 'lai.device';

export function loadSession(): DeviceSession | null {
  try {
    const s = JSON.parse(localStorage.getItem(KEY) ?? 'null');
    return s?.token ? s : null;
  } catch {
    return null;
  }
}

export function saveSession(s: DeviceSession) {
  localStorage.setItem(KEY, JSON.stringify(s));
}

export function clearSession() {
  localStorage.removeItem(KEY);
}

/** A friendly default name and the platform value the server understands. */
export function guessDevice(ua = navigator.userAgent): { name: string; platform: string } {
  if (/iPhone/i.test(ua)) return { name: 'iPhone', platform: 'ios' };
  if (/iPad/i.test(ua) || (/Macintosh/i.test(ua) && navigator.maxTouchPoints > 1)) return { name: 'iPad', platform: 'ios' };
  if (/Android/i.test(ua)) return { name: /Mobile/i.test(ua) ? 'Android phone' : 'Android tablet', platform: 'android' };
  if (/Windows/i.test(ua)) return { name: 'Windows PC', platform: 'windows' };
  if (/Macintosh|Mac OS X/i.test(ua)) return { name: 'Mac', platform: 'macos' };
  if (/Linux/i.test(ua)) return { name: 'Linux PC', platform: 'linux' };
  return { name: 'My device', platform: 'web' };
}
