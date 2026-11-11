import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';

import { api, ApiError, configureApi } from './api';
import { deviceLanguage, STRINGS, type Language, type Strings } from './i18n';
import { getItem, setItem } from './storage';

export type SessionStatus = 'loading' | 'signedOut' | 'needsConsent' | 'needsProfile' | 'ready';

interface Session {
  status: SessionStatus;
  language: Language;
  t: Strings;
  setLanguage: (l: Language) => void;
  signIn: (email: string, password: string, mode: 'login' | 'register') => Promise<void>;
  signOut: () => Promise<void>;
  refresh: () => Promise<void>;
}

const SessionContext = createContext<Session | null>(null);

const TOKEN_KEY = 'luma.token';
const LANG_KEY = 'luma.language';

export function SessionProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<SessionStatus>('loading');
  const [language, setLang] = useState<Language>(deviceLanguage());

  const signOut = useCallback(async () => {
    configureApi({ token: null });
    await setItem(TOKEN_KEY, null);
    setStatus('signedOut');
  }, []);

  const refresh = useCallback(async () => {
    try {
      const consents = await api.consents();
      if (!consents.find((c) => c.type === 'HealthDataProcessing')?.granted) {
        setStatus('needsConsent');
        return;
      }
      await api.profile();
      setStatus('ready');
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) setStatus('needsProfile');
      else if (e instanceof ApiError && e.status === 401) await signOut();
      else if (e instanceof ApiError && e.status === 403) setStatus('needsConsent');
      else setStatus('ready');
    }
  }, [signOut]);

  useEffect(() => {
    configureApi({ onUnauthorized: () => void signOut() });
    (async () => {
      const savedLang = (await getItem(LANG_KEY)) as Language | null;
      if (savedLang === 'en' || savedLang === 'pt-BR') setLang(savedLang);
      configureApi({ language: savedLang ?? deviceLanguage() });
      const token = await getItem(TOKEN_KEY);
      if (!token) {
        setStatus('signedOut');
        return;
      }
      configureApi({ token });
      await refresh();
    })();
  }, [refresh, signOut]);

  const setLanguage = useCallback((l: Language) => {
    setLang(l);
    configureApi({ language: l });
    void setItem(LANG_KEY, l);
  }, []);

  const signIn = useCallback(
    async (email: string, password: string, mode: 'login' | 'register') => {
      const res = mode === 'login' ? await api.login(email, password) : await api.register(email, password, language);
      configureApi({ token: res.accessToken });
      await setItem(TOKEN_KEY, res.accessToken);
      await refresh();
    },
    [language, refresh],
  );

  const value = useMemo<Session>(
    () => ({ status, language, t: STRINGS[language], setLanguage, signIn, signOut, refresh }),
    [status, language, setLanguage, signIn, signOut, refresh],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): Session {
  const s = useContext(SessionContext);
  if (!s) throw new Error('useSession must be used inside SessionProvider');
  return s;
}
