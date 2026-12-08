import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import uk from './locales/uk.json';
import en from './locales/en.json';

const saved = typeof localStorage !== 'undefined' ? localStorage.getItem('lang') : null;

/** Ініціалізація локалізації (uk за замовчуванням). */
void i18n.use(initReactI18next).init({
  resources: { uk: { translation: uk }, en: { translation: en } },
  lng: saved ?? 'uk',
  fallbackLng: 'uk',
  interpolation: { escapeValue: false },
});

/** Перемикає мову інтерфейсу та запам'ятовує вибір. */
export function setLanguage(lng: 'uk' | 'en') {
  localStorage.setItem('lang', lng);
  document.documentElement.lang = lng;
  return i18n.changeLanguage(lng);
}

export default i18n;
