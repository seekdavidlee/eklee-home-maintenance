import { useCallback, useState } from 'react';
import { AuthenticatedTemplate, MsalProvider } from '@azure/msal-react';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { CssBaseline, ThemeProvider } from '@mui/material';
import type { Session } from './auth/session';
import { SessionContext } from './auth/context';
import { AccessBoundary } from './auth/AccessBoundary';
import { AccessGate } from './auth/AccessGate';
import { useAccess } from './auth/accessContext';
import { createApiClient } from './services/apiClient';
import { createApi } from './services/api';
import { ActivityLookup } from './services/activityLookup';
import { RuntimeContext } from './services/Runtime';
import { AppLayout } from './components/Layout/AppLayout';
import { NotFound } from './components/States';
import { Activities } from './pages/Activities';
import { Dashboard } from './pages/Dashboard';
import { ActivityDetails } from './pages/ActivityDetails';
import { EditEquipment, EquipmentList, NewEquipment } from './pages/Equipment';
import { Users } from './pages/Users';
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
  const routes = <RuntimeContext.Provider value={{ ...services, revision, changed }}>
    <BrowserRouter><AppRoutes /></BrowserRouter>
  </RuntimeContext.Provider>;
  const renderAccess = (content: React.ReactNode) => <SessionContext.Provider value={session}>
    <AccessBoundary><AccessGate api={services.api}>{content}</AccessGate></AccessBoundary>
  </SessionContext.Provider>;
  return <ThemeProvider theme={theme}><CssBaseline />
    {import.meta.env.VITE_RUNNER_E2E === 'true' ? renderAccess(routes) :
      <MsalProvider instance={session.instance}>
        {renderAccess(<AuthenticatedTemplate>{routes}</AuthenticatedTemplate>)}
      </MsalProvider>}
  </ThemeProvider>;
}

export function AppRoutes() {
  const access = useAccess();
  return <Routes>
    <Route element={<AppLayout />}>
      <Route index element={<Dashboard />} />
      <Route path="activities" element={<Activities />} />
      <Route path="activities/:id" element={<ActivityDetails />} />
      <Route path="equipment" element={<EquipmentList />} />
      <Route path="equipment/new" element={<NewEquipment />} />
      <Route path="equipment/:id" element={<EditEquipment />} />
      <Route path="users" element={access?.role === 'Admin' ? <Users /> : <NotFound />} />
      <Route path="*" element={<NotFound />} />
    </Route>
  </Routes>;
}