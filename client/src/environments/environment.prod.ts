const runtimeApiUrl =
  typeof window !== 'undefined' && (window as any).__FIRMEZA_API_URL__
    ? String((window as any).__FIRMEZA_API_URL__).replace(/\/+$/, '')
    : null;

export const environment = {
  production: true,
  apiUrl: runtimeApiUrl || 'https://firmeza-backend.onrender.com/api',
  supabase: {
    url: 'https://xyvrokjljkbzcuosmvgy.supabase.co',
    publishableKey: 'sb_publishable_uBI4Y6lUjqzOdYSOfZH8fg_p9Yb7jGo'
  }
};
