import api from "../services/api";
import { useAppName } from "../features/branding/hooks/useBrandConfig";

import React, { useCallback, useEffect, useState } from 'react';
import { Outlet, useNavigate } from 'react-router-dom';
import { AppShell } from './AppShell';
import { useNavItems } from './useNavItems';
import { StepUpDialog } from '../features/auth/StepUpDialog';

type ThemeMode = 'light' | 'dark';

const THEME_KEY = 'tradiehunter-theme';
/** Key used before the rename; read once so a saved choice survives (decision D4). */
const LEGACY_THEME_KEY = 'fixo-theme';

function getInitialTheme(): ThemeMode {
  const stored = localStorage.getItem(THEME_KEY) ?? localStorage.getItem(LEGACY_THEME_KEY);
  if (stored === 'light' || stored === 'dark') return stored;
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

const AdminLayout: React.FC = () => {
  const navigate = useNavigate();
  const [theme, setTheme] = useState<ThemeMode>(getInitialTheme);
  const appName = useAppName();
  const navItems = useNavItems();

  useEffect(() => {
    document.documentElement.setAttribute("data-theme", theme);
    localStorage.setItem(THEME_KEY, theme);
    localStorage.removeItem(LEGACY_THEME_KEY);
  }, [theme]);

  // The static <title> in index.html is the pre-config paint; once the brand
  // name is known it takes over so the tab matches a partner's rebrand.
  useEffect(() => {
    document.title = `${appName} Admin`;
  }, [appName]);

  const [adminName, setAdminName] = useState<string>('Admin');

  useEffect(() => {
    // Fetch profile instead of parsing JWT
    api.get('/auth/admin-me').then(res => {
      if (res.data.name) setAdminName(res.data.name);
    }).catch(() => {});
  }, []);

  const handleLogout = useCallback(async () => {
    try {
      await api.post('/auth/admin-logout');
    } finally {
      navigate('/login', { replace: true });
    }
  }, [navigate]);

  const toggleTheme = useCallback(() => {
    setTheme((t) => (t === 'light' ? 'dark' : 'light'));
  }, []);

  return (
    <AppShell
      navItems={navItems}
      theme={theme}
      onToggleTheme={toggleTheme}
      adminName={adminName}
      onLogout={handleLogout}
    >
      <Outlet />
      <StepUpDialog />
    </AppShell>
  );
};

export default AdminLayout;
