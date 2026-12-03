import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { Role } from './models';

/** An account on a published demo password may only open the profile page (to set a new password). */
function passwordChangeRedirect(url: string) {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.user()?.mustChangePassword && !url.startsWith('/profile') ? router.createUrlTree(['/profile']) : null;
}

export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isLoggedIn()) return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  return passwordChangeRedirect(state.url) ?? true;
};

export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isLoggedIn() ? router.createUrlTree([auth.homeFor(auth.role())]) : true;
};

export function roleGuard(role: Role): CanActivateFn {
  return (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    if (!auth.isLoggedIn()) return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
    const forced = passwordChangeRedirect(state.url);
    if (forced) return forced;
    return auth.role() === role ? true : router.createUrlTree([auth.homeFor(auth.role())]);
  };
}

/** Entry point: the app always opens on the login page, or the user's home when already signed in. */
export const landingGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return router.createUrlTree([auth.isLoggedIn() ? auth.homeFor(auth.role()) : '/login']);
};
