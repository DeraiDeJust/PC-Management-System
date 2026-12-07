(() => {
    const sidebar = document.getElementById('sidebar');
    if (!sidebar) return;

    const pageName = window.location.pathname.split('/').pop() || 'index.html';
    const requestedSection = new URLSearchParams(window.location.search).get('section');
    const isDashboard = pageName === 'index.html';
    const validDashboardSections = ['dashboard', 'clients', 'sessions'];
    const activeKey = isDashboard
        ? validDashboardSections.includes(requestedSection) ? requestedSection : 'dashboard'
        : ({
            'user-management.html': 'users',
            'time-management.html': 'time-management',
            'reports.html': 'reports',
            'restrictions.html': 'restrictions',
            'view-screen.html': 'view-screen',
            'system-info.html': 'system-info',
            'about.html': 'about',
            'quotes.html': 'quotes'
        }[pageName] || '');

    const navigation = [
        {
            title: 'Main',
            links: [
                { key: 'dashboard', label: 'Dashboard', icon: 'fa-tachometer-alt', href: '/admin/index.html?v=5' },
                { key: 'clients', label: 'Komputer', icon: 'fa-desktop', href: '/admin/index.html?section=clients&v=5', badgeId: 'onlineClients' },
                { key: 'sessions', label: 'Sesi', icon: 'fa-clock', href: '/admin/index.html?section=sessions&v=5', badgeId: 'activeSessionsBadge' }
            ]
        },
        {
            title: 'Management',
            links: [
                { key: 'users', label: 'Pengguna', icon: 'fa-users', href: '/admin/user-management.html?v=5' },
                { key: 'time-management', label: 'Waktu', icon: 'fa-hourglass-half', href: '/admin/time-management.html?v=3' },
                { key: 'quotes', label: 'Quotes', icon: 'fa-quote-left', href: '/admin/quotes.html?v=1' },
                { key: 'reports', label: 'Laporan', icon: 'fa-chart-bar', href: '/admin/reports.html?v=7' }
            ]
        },
        {
            title: 'Control',
            links: [
                { key: 'view-screen', label: 'Lihat Layar', icon: 'fa-desktop', href: '/admin/view-screen.html?v=20' },
                { key: 'restrictions', label: 'Pembatasan', icon: 'fa-ban', href: '/admin/restrictions.html?v=3' },
                { key: 'system-info', label: 'Info Sistem', icon: 'fa-info-circle', href: '/admin/system-info.html?v=8' }
            ]
        },
        {
            title: 'Tentang',
            links: [
                { key: 'about', label: 'Tentang Proyek', icon: 'fa-code-branch', href: '/admin/about.html?v=1' }
            ]
        }
    ];

    const sections = navigation.map(section => `
        <nav class="nav-section" aria-label="${section.title}">
            <div class="nav-section-title">${section.title}</div>
            ${section.links.map(link => {
                const active = link.key === activeKey;
                const clickHandler = isDashboard && ['clients', 'sessions'].includes(link.key)
                    ? ` onclick="showSection('${link.key}', event)"`
                    : '';
                const newTab = link.newTab ? ' target="_blank" rel="noopener"' : '';
                const badge = link.badgeId ? `<span class="badge" id="${link.badgeId}">0</span>` : '';
                return `<a href="${link.href}" class="nav-item${active ? ' active' : ''}" data-nav-key="${link.key}"${clickHandler}${newTab}>
                    <i class="fas ${link.icon}" aria-hidden="true"></i>
                    <span>${link.label}</span>${badge}
                </a>`;
            }).join('')}
        </nav>`).join('');

    sidebar.innerHTML = sections;
    document.body.classList.add('admin-shell-ready');

    const prefetchedAdminPages = new Set();
    function prefetchAdminPage(link) {
        if (link.target === '_blank' || (isDashboard && ['clients', 'sessions'].includes(link.dataset.navKey)))
            return;

        const destination = new URL(link.href, window.location.href);
        if (destination.origin !== window.location.origin ||
            !destination.pathname.startsWith('/admin/') ||
            destination.pathname === window.location.pathname ||
            prefetchedAdminPages.has(destination.href))
            return;

        prefetchedAdminPages.add(destination.href);
        const prefetch = document.createElement('link');
        prefetch.rel = 'prefetch';
        prefetch.as = 'document';
        prefetch.href = destination.href;
        document.head.append(prefetch);
    }

    sidebar.querySelectorAll('a.nav-item[data-nav-key]').forEach(link => {
        link.addEventListener('pointerenter', () => prefetchAdminPage(link), { once: true });
        link.addEventListener('focus', () => prefetchAdminPage(link), { once: true });
    });

    const staffTokenKey = 'cafe.staffToken';
    const staffTabSessionKey = 'cafe.staffTabSessionActive';
    const nativeFetch = window.fetch.bind(window);
    let authOverlay;
    let authMessage;

    function dispatchAuthState(authenticated, username = '') {
        window.dispatchEvent(new CustomEvent('admin:auth-changed', {
            detail: { authenticated, username }
        }));
    }

    function clearStaffSession() {
        sessionStorage.removeItem(staffTokenKey);
        sessionStorage.removeItem(staffTabSessionKey);
        dispatchAuthState(false);
        showLogin('Anda telah keluar. Login kembali untuk melanjutkan.');
    }

    function showLogin(message = '') {
        if (authOverlay) authOverlay.hidden = false;
        if (authMessage) authMessage.textContent = message;
        document.body.classList.add('admin-auth-required');
    }

    function showAdmin(username) {
        if (authOverlay) authOverlay.hidden = true;
        document.body.classList.remove('admin-auth-required');
        dispatchAuthState(true, username);
    }

    function createAuthOverlay() {
        const styles = document.createElement('style');
        styles.textContent = `
            .admin-auth-overlay { position:fixed; inset:0; z-index:20000; display:grid; place-items:center; padding:20px; background:rgba(15,31,36,.78); backdrop-filter:blur(5px); }
            .admin-auth-overlay[hidden] { display:none; }
            .admin-auth-panel { width:min(100%,420px); padding:28px; border:1px solid #d9e1e3; border-radius:6px; background:#fff; color:#20313a; box-shadow:0 22px 70px rgba(0,0,0,.25); }
            .admin-auth-panel h1 { margin:0 0 6px; font:700 1.35rem 'Segoe UI',sans-serif; }
            .admin-auth-panel p { margin:0 0 20px; color:#61717a; font: .9rem/1.5 'Segoe UI',sans-serif; }
            .admin-auth-panel label { display:block; margin:0 0 6px; color:#42545c; font:600 .8rem 'Segoe UI',sans-serif; }
            .admin-auth-panel input { display:block; width:100%; min-height:42px; margin-bottom:14px; padding:9px 11px; border:1px solid #bac8cb; border-radius:4px; background:#fff; color:#20313a; font: .95rem 'Segoe UI',sans-serif; }
            .admin-auth-panel input:focus { outline:2px solid #83c8bd; border-color:#147d78; }
            .admin-auth-panel button { width:100%; min-height:42px; border:0; border-radius:4px; background:#147d78; color:#fff; font:650 .9rem 'Segoe UI',sans-serif; cursor:pointer; }
            .admin-auth-panel button:disabled { opacity:.65; cursor:wait; }
            .admin-auth-error { min-height:20px; margin:0 0 12px; color:#b74738; font: .82rem 'Segoe UI',sans-serif; }
            .admin-global-header-controls { display:flex; flex:0 0 auto; align-items:center; justify-content:flex-end; gap:10px; margin-left:auto; }
            .admin-global-header-controls .theme-toggle,
            .admin-global-header-controls #themeToggle { flex:0 0 auto; margin:0; }
            .admin-user-badge { display:inline-flex; min-height:34px; align-items:center; gap:7px; padding:0 10px; border:1px solid var(--border-color, #cbd4dc); border-radius:4px; color:var(--text-primary, #29363f); font:600 .82rem 'Segoe UI',sans-serif; white-space:nowrap; }
            .admin-user-badge i { color:var(--primary-color, #2f6796); }
            .admin-auth-logout { min-height:34px; margin:0; padding:0 11px; border:1px solid var(--border-color, #cbd4dc); border-radius:4px; background:transparent; color:var(--text-primary, #29363f); font:600 .78rem 'Segoe UI',sans-serif; white-space:nowrap; cursor:pointer; }
            .admin-auth-logout:hover { background:var(--bg-tertiary, #edf1f5); }
            @media (max-width:560px) { .admin-global-header-controls { gap:6px; } .admin-user-badge { padding:0 7px; } }
            @media (prefers-reduced-motion: reduce) { .admin-auth-overlay { backdrop-filter:none; } }
        `;
        document.head.append(styles);

        authOverlay = document.createElement('div');
        authOverlay.className = 'admin-auth-overlay';
        authOverlay.setAttribute('role', 'dialog');
        authOverlay.setAttribute('aria-modal', 'true');
        authOverlay.setAttribute('aria-labelledby', 'adminAuthTitle');
        authOverlay.innerHTML = `
            <form class="admin-auth-panel" id="adminAuthForm">
                <h1 id="adminAuthTitle">Login petugas</h1>
                <p>Akses dashboard memerlukan akun Admin atau Operator.</p>
                <label for="adminAuthUsername">Nama pengguna</label>
                <input id="adminAuthUsername" name="username" autocomplete="username" required>
                <label for="adminAuthPassword">Kata sandi</label>
                <input id="adminAuthPassword" name="password" type="password" autocomplete="current-password" required>
                <div class="admin-auth-error" id="adminAuthMessage" aria-live="polite"></div>
                <button type="submit">Masuk ke dashboard</button>
            </form>`;
        document.body.append(authOverlay);
        authMessage = authOverlay.querySelector('#adminAuthMessage');
        authOverlay.querySelector('#adminAuthForm').addEventListener('submit', loginStaff);

        const header = document.querySelector('.header');
        const headerActions = header?.querySelector('.header-actions, .header-right') || header;
        if (header && headerActions) {
            header.querySelectorAll('.header-right span').forEach(label => {
                if (label.textContent.trim().toLowerCase() === 'admin') {
                    (label.closest('div') || label).remove();
                }
            });

            const controls = document.createElement('div');
            controls.className = 'admin-global-header-controls';

            const themeButton = header.querySelector('.theme-toggle, #themeToggle');
            if (themeButton) controls.append(themeButton);

            const adminBadge = document.createElement('span');
            adminBadge.className = 'admin-user-badge';
            adminBadge.innerHTML = '<i class="fas fa-user-circle" aria-hidden="true"></i><span>Admin</span>';
            controls.append(adminBadge);

        const logoutButton = document.createElement('button');
        logoutButton.type = 'button';
        logoutButton.className = 'admin-auth-logout';
        logoutButton.textContent = 'Keluar';
        logoutButton.title = 'Akhiri sesi dashboard';
        logoutButton.addEventListener('click', clearStaffSession);
            controls.append(logoutButton);
            headerActions.append(controls);
        }
    }

    async function loginStaff(event) {
        event.preventDefault();
        const form = event.currentTarget;
        const button = form.querySelector('button[type="submit"]');
        const username = form.elements.username.value.trim();
        const password = form.elements.password.value;
        button.disabled = true;
        authMessage.textContent = '';

        try {
            const response = await nativeFetch('/api/auth/staff-login', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ username, password })
            });

            let result = {};
            const contentType = response.headers.get('content-type') || '';
            if (contentType.includes('application/json')) {
                result = await response.json();
            } else {
                const text = await response.text();
                throw new Error(response.ok ? 'Format respon server tidak valid.' : (text || `Kesalahan server (${response.status})`));
            }

            if (!response.ok) throw new Error(result.message || 'Nama pengguna atau kata sandi salah.');

            sessionStorage.setItem(staffTokenKey, result.token);
            sessionStorage.setItem(staffTabSessionKey, '1');
            form.reset();
            window.location.reload();
        } catch (error) {
            authMessage.textContent = error.message || 'Login gagal. Periksa koneksi server.';
        } finally {
            button.disabled = false;
        }
    }

    window.fetch = async (input, options = {}) => {
        const rawUrl = typeof input === 'string'
            ? input
            : (input instanceof URL ? input.href : (input && input.url ? input.url : String(input)));
        const requestUrl = new URL(rawUrl, window.location.href);
        const token = sessionStorage.getItem(staffTokenKey);
        const isStaffLogin = requestUrl.pathname === '/api/auth/staff-login';
        let requestOptions = options;

        if (token && requestUrl.origin === window.location.origin && requestUrl.pathname.startsWith('/api/') && !isStaffLogin) {
            const headers = new Headers(options.headers || (input instanceof Request ? input.headers : undefined));
            headers.set('Authorization', `Bearer ${token}`);
            requestOptions = { ...options, headers };
        }

        return nativeFetch(input, requestOptions);
    };

    window.AdminAuth = {
        logout: clearStaffSession,
        getToken: () => sessionStorage.getItem(staffTokenKey)
    };

    createAuthOverlay();
    const storedToken = sessionStorage.getItem(staffTokenKey);
    const hasActiveTabSession = sessionStorage.getItem(staffTabSessionKey) === '1' || Boolean(storedToken);
    if (storedToken && !sessionStorage.getItem(staffTabSessionKey)) {
        sessionStorage.setItem(staffTabSessionKey, '1');
    }

    if (hasActiveTabSession) showAdmin('');
    else showLogin();

    (async () => {
        const token = storedToken;
        if (!token) return;
        try {
            const response = await nativeFetch('/api/auth/staff-session', {
                headers: { Authorization: `Bearer ${token}` }
            });
            if (!response.ok) {
                document.body.dataset.staffApiSession = 'unavailable';
                return;
            }
            const session = await response.json();
            showAdmin(session.username || '');
        } catch {
            document.body.dataset.staffApiSession = 'unavailable';
        }
    })();

    async function refreshSidebarBadges() {
        try {
            const [clientsResponse, statsResponse] = await Promise.all([
                fetch('/api/admin/clients'),
                fetch('/api/admin/stats')
            ]);
            if (!clientsResponse.ok || !statsResponse.ok) return;

            const [clients, stats] = await Promise.all([
                clientsResponse.json(),
                statsResponse.json()
            ]);
            const onlineClientsBadge = document.getElementById('onlineClients');
            const activeSessionsBadge = document.getElementById('activeSessionsBadge');

            if (onlineClientsBadge) {
                onlineClientsBadge.textContent = clients.filter(client => client.isOnline === true).length;
            }
            if (activeSessionsBadge) {
                activeSessionsBadge.textContent = stats.activeSessions || 0;
            }
        } catch (error) {
            console.error('Error refreshing sidebar badges:', error);
        }
    }

    refreshSidebarBadges();
    window.setInterval(refreshSidebarBadges, 5000);

    document.querySelectorAll('.nav-toggle, .mobile-menu-toggle, .admin-sidebar-backdrop').forEach(el => el.remove());

    // Drawer header for mobile sidebar
    const drawerHeader = document.createElement('div');
    drawerHeader.className = 'sidebar-drawer-header';
    drawerHeader.innerHTML = `
        <div class="sidebar-drawer-brand">
            <div class="drawer-logo" aria-hidden="true"></div>
            <div class="drawer-text">
                <strong>PC MANAGEMENT</strong>
                <span>Dinas Kominfo Tuban</span>
            </div>
        </div>
        <button type="button" class="sidebar-drawer-close" aria-label="Tutup Menu">
            <i class="fas fa-times" aria-hidden="true"></i>
        </button>
    `;
    sidebar.prepend(drawerHeader);

    // Sidebar backdrop overlay
    const backdrop = document.createElement('div');
    backdrop.className = 'admin-sidebar-backdrop';
    backdrop.setAttribute('aria-hidden', 'true');
    document.body.append(backdrop);

    const sidebarToggle = document.createElement('button');
    sidebarToggle.type = 'button';
    sidebarToggle.className = 'admin-sidebar-toggle nav-toggle mobile-menu-toggle';
    sidebarToggle.setAttribute('aria-label', 'Buka navigasi');
    sidebarToggle.setAttribute('aria-controls', 'sidebar');
    sidebarToggle.setAttribute('aria-expanded', 'false');
    sidebarToggle.innerHTML = '<i class="fas fa-bars" aria-hidden="true"></i>';
    document.body.append(sidebarToggle);

    function closeSidebar() {
        sidebar.classList.remove('active');
        backdrop.classList.remove('active');
        sidebarToggle.setAttribute('aria-expanded', 'false');
        document.body.classList.remove('sidebar-open');
    }

    function openSidebar() {
        sidebar.classList.add('active');
        backdrop.classList.add('active');
        sidebarToggle.setAttribute('aria-expanded', 'true');
        document.body.classList.add('sidebar-open');
    }

    sidebarToggle.addEventListener('click', event => {
        event.stopPropagation();
        if (sidebar.classList.contains('active')) {
            closeSidebar();
        } else {
            openSidebar();
        }
    });

    drawerHeader.querySelector('.sidebar-drawer-close').addEventListener('click', closeSidebar);
    backdrop.addEventListener('click', closeSidebar);

    // Auto-close drawer when clicking any nav item on mobile
    sidebar.querySelectorAll('a.nav-item').forEach(link => {
        link.addEventListener('click', () => {
            if (window.innerWidth <= 768) {
                closeSidebar();
            }
        });
    });

    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && sidebar.classList.contains('active')) {
            closeSidebar();
        }
    });

    window.addEventListener('resize', () => {
        if (window.innerWidth > 768) {
            closeSidebar();
        }
    });

    if (isDashboard && activeKey !== 'dashboard') {
        document.addEventListener('DOMContentLoaded', () => {
            if (typeof window.showSection === 'function') window.showSection(activeKey);
        });
    }
})();