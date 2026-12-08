import { Routes } from '@angular/router';
import { authGuard, roleGuard, guestGuard, landingGuard } from './core/guards';

export const routes: Routes = [
  // Opening the app shows the login page (or the signed-in user's home)
  { path: '', pathMatch: 'full', canActivate: [landingGuard], children: [] },
  { path: 'home', canActivate: [roleGuard('User')], loadComponent: () => import('./pages/home').then((m) => m.HomePage) },
  { path: 'login', canActivate: [guestGuard], loadComponent: () => import('./pages/auth/login').then((m) => m.LoginPage) },
  { path: 'register', canActivate: [guestGuard], loadComponent: () => import('./pages/auth/register').then((m) => m.RegisterPage) },
  {
    path: 'forgot-password',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth/forgot-password').then((m) => m.ForgotPasswordPage),
  },
  {
    path: 'register-provider',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/auth/register-provider').then((m) => m.RegisterProviderPage),
  },
  { path: 'search', canActivate: [authGuard], loadComponent: () => import('./pages/search').then((m) => m.SearchPage) },
  { path: 'courts/:id', canActivate: [authGuard], loadComponent: () => import('./pages/facility-detail').then((m) => m.FacilityDetailPage) },
  { path: 'providers/:id', canActivate: [authGuard], loadComponent: () => import('./pages/provider-detail').then((m) => m.ProviderDetailPage) },
  { path: 'pay/:id', canActivate: [roleGuard('User')], loadComponent: () => import('./pages/payment').then((m) => m.PaymentPage) },
  { path: 'bookings', canActivate: [roleGuard('User')], loadComponent: () => import('./pages/my-bookings').then((m) => m.MyBookingsPage) },
  { path: 'membership', canActivate: [roleGuard('User')], loadComponent: () => import('./pages/membership').then((m) => m.MembershipPage) },
  { path: 'notifications', canActivate: [authGuard], loadComponent: () => import('./pages/notifications').then((m) => m.NotificationsPage) },
  { path: 'profile', canActivate: [authGuard], loadComponent: () => import('./pages/profile').then((m) => m.ProfilePage) },

  {
    path: 'provider',
    canActivate: [roleGuard('Provider')],
    loadComponent: () => import('./provider/provider-layout').then((m) => m.ProviderLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', loadComponent: () => import('./provider/dashboard').then((m) => m.ProviderDashboardPage) },
      { path: 'profile', loadComponent: () => import('./provider/business-profile').then((m) => m.BusinessProfilePage) },
      { path: 'photos', loadComponent: () => import('./provider/photos').then((m) => m.PhotosPage) },
      { path: 'facilities', loadComponent: () => import('./provider/facilities').then((m) => m.FacilitiesPage) },
      { path: 'availability', loadComponent: () => import('./provider/availability').then((m) => m.AvailabilityPage) },
      { path: 'bookings', loadComponent: () => import('./provider/bookings').then((m) => m.ProviderBookingsPage) },
      { path: 'customers', loadComponent: () => import('./provider/customers').then((m) => m.CustomersPage) },
      { path: 'payments', loadComponent: () => import('./provider/payments').then((m) => m.ProviderPaymentsPage) },
      { path: 'reviews', loadComponent: () => import('./provider/reviews').then((m) => m.ProviderReviewsPage) },
      { path: 'reports', loadComponent: () => import('./provider/reports').then((m) => m.ProviderReportsPage) },
      { path: 'payout', loadComponent: () => import('./provider/payout').then((m) => m.PayoutPage) },
      { path: 'subscription', loadComponent: () => import('./provider/subscription').then((m) => m.SubscriptionPage) },
    ],
  },

  {
    path: 'admin',
    canActivate: [roleGuard('Admin')],
    loadComponent: () => import('./admin/admin-layout').then((m) => m.AdminLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: 'dashboard', loadComponent: () => import('./admin/dashboard').then((m) => m.AdminDashboardPage) },
      { path: 'users', loadComponent: () => import('./admin/users').then((m) => m.AdminUsersPage) },
      { path: 'providers', loadComponent: () => import('./admin/providers').then((m) => m.AdminProvidersPage) },
      { path: 'categories', loadComponent: () => import('./admin/categories').then((m) => m.AdminCategoriesPage) },
      { path: 'locations', loadComponent: () => import('./admin/locations').then((m) => m.AdminLocationsPage) },
      { path: 'service-areas', loadComponent: () => import('./admin/service-areas').then((m) => m.AdminServiceAreasPage) },
      { path: 'facilities', loadComponent: () => import('./admin/facilities').then((m) => m.AdminFacilitiesPage) },
      // bookings, payments, refunds and venue payouts share one screen (tabs); the old addresses open the right tab
      { path: 'bookings', loadComponent: () => import('./admin/bookings-money').then((m) => m.AdminBookingsMoneyPage) },
      { path: 'payments', redirectTo: '/admin/bookings?tab=payments' },
      { path: 'plan-payments', loadComponent: () => import('./admin/plan-payments').then((m) => m.AdminPlanPaymentsPage) },
      { path: 'refunds', redirectTo: '/admin/bookings?tab=refunds' },
      { path: 'settlements', redirectTo: '/admin/bookings?tab=payouts' },
      // reviews, complaints and coupons share one screen (tabs); the old addresses open the right tab
      { path: 'feedback', loadComponent: () => import('./admin/feedback').then((m) => m.AdminFeedbackPage) },
      { path: 'reviews', redirectTo: '/admin/feedback' },
      { path: 'complaints', redirectTo: '/admin/feedback?tab=complaints' },
      { path: 'coupons', redirectTo: '/admin/feedback?tab=coupons' },
      { path: 'subscriptions', loadComponent: () => import('./admin/subscriptions').then((m) => m.AdminSubscriptionsPage) },
      { path: 'integrations', loadComponent: () => import('./admin/integrations').then((m) => m.AdminIntegrationsPage) },
      { path: 'reports', loadComponent: () => import('./admin/reports').then((m) => m.AdminReportsPage) },
    ],
  },

  { path: '**', redirectTo: 'login' },
];
