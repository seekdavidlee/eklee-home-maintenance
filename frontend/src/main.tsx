import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { PublicClientApplication } from '@azure/msal-browser';
import { MsalProvider } from '@azure/msal-react';
import { FluentProvider, webLightTheme } from '@fluentui/react-components';
import App from './App';
import './styles.css';

const clientId = import.meta.env.VITE_AZURE_AD_CLIENT_ID;
const msalInstance = clientId
  ? new PublicClientApplication({
      auth: {
        clientId,
        authority: import.meta.env.VITE_AZURE_AD_AUTHORITY || 'https://login.microsoftonline.com/common',
        redirectUri: import.meta.env.VITE_AZURE_AD_REDIRECT_URI || window.location.origin,
      },
      cache: { cacheLocation: 'localStorage' },
    })
  : null;

async function start() {
  if (msalInstance) {
    await msalInstance.initialize();
    await msalInstance.handleRedirectPromise();
  }

  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <FluentProvider theme={webLightTheme}>
        {msalInstance ? (
          <MsalProvider instance={msalInstance}>
            <App authEnabled />
          </MsalProvider>
        ) : (
          <App authEnabled={false} />
        )}
      </FluentProvider>
    </StrictMode>,
  );
}

void start();
