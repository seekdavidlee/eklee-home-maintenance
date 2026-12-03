import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { Alert, Container, CssBaseline, ThemeProvider, Typography } from '@mui/material';
import '@fontsource/source-sans-3/latin-400.css';
import '@fontsource/source-sans-3/latin-600.css';
import '@fontsource/source-sans-3/latin-700.css';
import { App } from './App';
import { ConfigurationError, loadConfig } from './config';
import { createSession } from './auth/session';
import { theme } from './theme';

async function main() {
  const root = createRoot(document.getElementById('root')!);
  try {
    const config = await loadConfig(import.meta.env, import.meta.env.VITE_RUNTIME_CONFIG === 'true');
    const session = createSession(config);
    if (import.meta.env.VITE_RUNNER_E2E === 'true') session.setStatus('ready');
    else await session.initialize();
    root.render(<StrictMode><App session={session} /></StrictMode>);
  } catch (error) {
    root.render(<ThemeProvider theme={theme}><CssBaseline /><Container component="main" maxWidth="sm" sx={{ py: 4 }}>
      <Typography variant="h1" sx={{ mb: 2 }}>{error instanceof ConfigurationError ? 'Configuration required' : 'Authentication unavailable'}</Typography>
      <Alert severity="error">{error instanceof ConfigurationError ? error.message : 'Could not initialize Microsoft sign-in. Check registration settings and the connection, then reload.'}</Alert>
    </Container></ThemeProvider>);
  }
}

void main();