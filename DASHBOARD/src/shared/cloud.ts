/**
 * The same web app runs in two places:
 * - on the AI computer itself (http://127.0.0.1:47800): the API is at /api;
 * - in the cloud (the page carries <meta name="lai-cloud">): many AI computers share one site, and each is addressed as /h/<hostId>/api.
 */
export const inCloud = (): boolean => typeof document !== 'undefined' && !!document.querySelector('meta[name="lai-cloud"]');

const HOST_ID = /^[a-z2-7]{12}$/;

export const isHostId = (id: string | null | undefined): id is string => !!id && HOST_ID.test(id);

/** Prefix for API paths: '' on the AI computer, '/h/<hostId>' in the cloud. */
export function hostBase(hostId: string | null | undefined): string {
  return inCloud() && isHostId(hostId) ? `/h/${hostId}` : '';
}

/** Where the device app lives: '/' on the AI computer, '/app' in the cloud (the landing page is '/'). */
export const clientHome = (): string => (inCloud() ? '/app' : '/');
