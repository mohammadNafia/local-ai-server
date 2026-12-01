import { createRoot } from 'react-dom/client';
import '../shared/styles.css';
import { ClientApp } from './ClientApp';

createRoot(document.getElementById('root')!).render(<ClientApp />);
