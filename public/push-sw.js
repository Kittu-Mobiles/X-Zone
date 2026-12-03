// X-Zone push service worker: shows notifications sent by the API, even when the site is closed.
// Handles both plain Web Push messages and Firebase Cloud Messaging messages.

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()));

self.addEventListener('push', (event) => {
  let data = {};
  try {
    data = event.data ? event.data.json() : {};
  } catch {
    data = { body: event.data ? event.data.text() : '' };
  }
  // Firebase wraps the fields: { data: { title, body, url, tag }, notification?: {...}, fcmMessageId, from }
  if (data && typeof data.data === 'object' && data.data !== null) {
    data = { ...(data.notification || {}), ...data.data };
  }

  event.waitUntil(
    Promise.all([
      self.registration.showNotification(data.title || 'X-Zone', {
        body: data.body || '',
        icon: 'logo-mark.png',
        badge: 'logo-mark.png',
        tag: data.tag,
        data: { url: data.url || '/notifications' },
      }),
      // let open tabs refresh the bell count right away
      self.clients
        .matchAll({ type: 'window', includeUncontrolled: true })
        .then((tabs) => tabs.forEach((t) => t.postMessage({ type: 'xzone-push' }))),
    ]),
  );
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const url = (event.notification.data && event.notification.data.url) || '/notifications';

  event.waitUntil(
    self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((tabs) => {
      const tab = tabs.find((t) => new URL(t.url).origin === self.location.origin);
      if (tab) {
        tab.postMessage({ type: 'xzone-open', url });
        return tab.focus();
      }
      return self.clients.openWindow(new URL(url, self.registration.scope).href);
    }),
  );
});
