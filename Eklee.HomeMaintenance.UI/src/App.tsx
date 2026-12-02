import { useCallback, useState } from 'react';
import { AuthenticatedTemplate, MsalProvider } from '@azure/msal-react';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { CssBaseline, ThemeProvider } from '@mui/material';
import type { Session } from './auth/session';
import { SessionContext } from './auth/context';
import { AccessBoundary } from './auth/AccessBoundary';
import { createApiClient } from './services/apiClient';
import { createApi } from './services/api';
import { ActivityLookup } from './services/activityLookup';
import { RuntimeContext } from './services/Runtime';
import { AppLayout } from './components/Layout/AppLayout';
import { NotFound } from './components/States';
import { Activities } from './pages/Activities';
import { ActivityDetails } from './pages/ActivityDetails';
import { History } from './pages/History';
import { EntryEditor } from './pages/EntryEditor';
import { theme } from './theme';

export function App({ session }: { session: Session }) {
  const [services] = useState(() => {
    const api = createApi(createApiClient(session));
    return { api, lookup: new ActivityLookup(api) };
  });
  const [revision, setRevision] = useState(0);
  const changed = useCallback((activities = false) => {
    if (activities) services.lookup.invalidate();
    setRevision(value => value + 1);
  }, [services]);
  return <ThemeProvider theme={theme}><CssBaseline />
    <MsalProvider instance={session.instance}>
      <SessionContext.Provider value={session}>
        <AccessBoundary>
          <AuthenticatedTemplate>
            <RuntimeContext.Provider value={{ ...services, revision, changed }}>
              <BrowserRouter><AppRoutes /></BrowserRouter>
            </RuntimeContext.Provider>
          </AuthenticatedTemplate>
        </AccessBoundary>
      </SessionContext.Provider>
    </MsalProvider>
  </ThemeProvider>;
}

export function AppRoutes() {
  return <Routes>
    <Route element={<AppLayout />}>
      <Route index element={<Activities />} />
      <Route path="activities/:id" element={<ActivityDetails />} />
      <Route path="maintenance-entries" element={<History />} />
      <Route path="maintenance-entries/new" element={<EntryEditor create />} />
      <Route path="maintenance-entries/:id" element={<EntryEditor />} />
      <Route path="*" element={<NotFound />} />
    </Route>
  </Routes>;
}