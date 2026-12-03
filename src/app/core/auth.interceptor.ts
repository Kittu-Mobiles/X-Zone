import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const token = auth.token();
  const request = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(request).pipe(
    catchError((err: HttpErrorResponse) => {
      // Expired / invalid token, or signed out by a password change or block -> back to login
      if (err.status === 401 && token && !req.url.includes('/auth/login')) {
        auth.logout();
      }
      // Account still on a demo password: the server only allows setting a new one
      if (err.status === 403 && err.error?.code === 'PASSWORD_CHANGE_REQUIRED') {
        auth.refresh();
        router.navigateByUrl('/profile');
      }
      return throwError(() => err);
    }),
  );
};
