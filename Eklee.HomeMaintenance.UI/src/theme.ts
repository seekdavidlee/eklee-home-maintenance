import { createTheme } from '@mui/material/styles';

export const theme = createTheme({
  palette: {
    mode: 'light',
    primary: { main: '#286448' },
    secondary: { main: '#A64742' },
    background: { default: '#F4F5F4', paper: '#FFFFFF' },
    text: { primary: '#252B28', secondary: '#606962' },
    divider: '#D6DDD8',
  },
  shape: { borderRadius: 4 },
  typography: {
    fontFamily: '"Source Sans 3", "Segoe UI", sans-serif',
    fontSize: 14,
    allVariants: { letterSpacing: 0 },
    h1: { fontSize: 24, fontWeight: 600, lineHeight: 1.25 },
    h2: { fontSize: 20, fontWeight: 600, lineHeight: 1.3 },
    h3: { fontSize: 16, fontWeight: 600 },
    body1: { fontSize: 14 },
    body2: { fontSize: 13 },
    button: { textTransform: 'none', fontWeight: 600, fontSize: 14 },
  },
  components: {
    MuiButton: { defaultProps: { disableElevation: true } },
    MuiTextField: { defaultProps: { size: 'small', fullWidth: true } },
    MuiTable: { defaultProps: { size: 'small' } },
    MuiTableCell: {
      styleOverrides: {
        root: { verticalAlign: 'top', overflowWrap: 'anywhere' },
        head: { backgroundColor: '#EDF0ED', fontWeight: 600, color: '#606962' },
      },
    },
    MuiCssBaseline: {
      styleOverrides: {
        '*': { letterSpacing: '0 !important' },
        body: { minWidth: 280 },
        'a, button': { overflowWrap: 'anywhere' },
        '@media (prefers-reduced-motion: reduce)': {
          '*, *::before, *::after': { animationDuration: '0.01ms !important', transitionDuration: '0.01ms !important' },
        },
      },
    },
  },
});