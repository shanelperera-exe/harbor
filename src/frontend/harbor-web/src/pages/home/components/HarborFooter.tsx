import { useLayoutEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { motion } from 'motion/react';
import { ArrowUpRight, Mail, Globe } from 'lucide-react';
import { FaGithub, FaLinkedin } from 'react-icons/fa';
import { ArrowRightIcon } from '../../../components/ui/icons';

interface HarborFooterProps {
  isLoggedIn: boolean;
}

const FOOTER_LINK_CLASS =
  'group/link inline-flex items-center gap-1.5 text-[15px] text-white/85 hover:text-white transition-all duration-200';

const EYEBROW_CLASS =
  'font-mono text-[11.5px] uppercase tracking-[0.16em] text-white/60 mb-5 pb-2.5 border-b border-white/15 font-medium';

export default function HarborFooter({ isLoggedIn }: HarborFooterProps) {
  const wordmarkGroupRef = useRef<SVGGElement>(null);
  const [wordmarkViewBox, setWordmarkViewBox] = useState('0 0 1254 290');

  useLayoutEffect(() => {
    let cancelled = false;

    const syncWordmarkBounds = () => {
      if (cancelled || !wordmarkGroupRef.current) return;
      const bbox = wordmarkGroupRef.current.getBBox();
      if (bbox.width <= 0 || bbox.height <= 0) return;

      const padX = 14;
      const padY = 10;
      setWordmarkViewBox(
        `${(bbox.x - padX).toFixed(1)} ${(bbox.y - padY).toFixed(1)} ${(bbox.width + padX * 2).toFixed(1)} ${(bbox.height + padY * 2).toFixed(1)}`
      );
    };

    syncWordmarkBounds();
    if (typeof document !== 'undefined' && 'fonts' in document) {
      document.fonts.ready.then(syncWordmarkBounds).catch(() => {});
    }

    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <footer
      className="w-full text-white relative overflow-hidden pt-20 lg:pt-28 pb-10"
      style={{
        background: 'linear-gradient(180deg, #172554 0%, #1d4ed8 65%, #2563eb 100%)',
      }}
    >
      {/* Subtle architectural blueprint lines */}
      <div
        aria-hidden="true"
        className="pointer-events-none absolute inset-0 opacity-20"
        style={{
          backgroundSize: '56px 56px',
          backgroundImage:
            'linear-gradient(to right, rgba(255, 255, 255, 0.14) 1px, transparent 1px), linear-gradient(to bottom, rgba(255, 255, 255, 0.14) 1px, transparent 1px)',
        }}
      />

      <div className="mx-auto w-full max-w-[1440px] px-5 md:px-10 lg:px-[78px] relative z-10 flex flex-col">
        {/* ── TOP FOOTER CTA ──────────────────────────────────────────────── */}
        <motion.div
          initial={{ opacity: 0, y: 20 }}
          whileInView={{ opacity: 1, y: 0 }}
          viewport={{ once: true, amount: 0.25 }}
          transition={{ duration: 0.5 }}
          className="pb-16 lg:pb-20 border-b border-white/20 flex flex-col lg:flex-row items-start lg:items-end justify-between gap-10"
        >
          <div className="flex flex-col gap-4 max-w-[720px]">
            <span className="font-mono text-[13px] uppercase tracking-[0.16em] text-white/75">
              Ready to Ship Faster?
            </span>
            <h2 className="font-['Roobert',sans-serif] font-roobert text-[40px] sm:text-[50px] lg:text-[64px] font-light tracking-tight leading-[1.04] text-white">
              Move from commit to
              <br />
              production in seconds.
            </h2>
            <p className="text-[17px] lg:text-[19px] text-white/80 font-light leading-[1.6] max-w-[580px]">
              Create your Harbor workspace, connect your GitHub repositories, and orchestrate every environment with full visibility.
            </p>
          </div>

          <div className="flex flex-wrap items-center gap-4 shrink-0">
            <Link
              to={isLoggedIn ? '/dashboard' : '/register'}
              className="group relative z-[1] inline-flex cursor-pointer items-center justify-between overflow-hidden whitespace-nowrap bg-white text-[#0f172a] hover:text-white h-[60px] text-[17px] font-medium py-[16px] px-[28px] gap-[14px] rounded-[2px] transition-colors duration-300"
            >
              <span className="pointer-events-none absolute inset-0 z-[0] block h-full w-full origin-right scale-x-0 group-hover:origin-left group-hover:scale-x-100 transition-transform duration-300 bg-[#0f172a]" />
              <span className="relative z-[1]">
                {isLoggedIn ? 'Open Dashboard' : 'Get Started Free'}
              </span>
              <ArrowRightIcon className="relative z-[1] w-[15px] h-[15px] transition-transform duration-300 group-hover:translate-x-1" />
            </Link>

            {!isLoggedIn && (
              <Link
                to="/login"
                className="h-[60px] px-[26px] inline-flex items-center justify-center border border-white/40 hover:border-white hover:bg-white/10 text-white transition-colors text-[17px] rounded-[2px]"
              >
                Sign In
              </Link>
            )}
          </div>
        </motion.div>

        {/* ── MULTI-COLUMN NAVIGATION ─────────────────────────────────────── */}
        <motion.div
          initial={{ opacity: 0, y: 18 }}
          whileInView={{ opacity: 1, y: 0 }}
          viewport={{ once: true, amount: 0.2 }}
          transition={{ duration: 0.5, delay: 0.08 }}
          className="py-14 lg:py-16 grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-[1fr_1fr_1fr_1.35fr] gap-10 lg:gap-12"
        >
          {/* Product */}
          <div>
            <h3 className={EYEBROW_CLASS}>01 / Product</h3>
            <ul className="flex flex-col gap-3.5">
              {[
                { label: 'Architecture', href: '#architecture' },
                { label: 'How It Works', href: '#how-it-works' },
                { label: 'Features', href: '#features' },
                { label: 'Multi-Cloud Integrations', href: '#integrations' },
                { label: 'Security & Governance', href: '#enterprise' },
              ].map((item) => (
                <li key={item.label}>
                  <a href={item.href} className={FOOTER_LINK_CLASS}>
                    <span className="transition-transform duration-200 group-hover/link:translate-x-0.5">
                      {item.label}
                    </span>
                    <ArrowUpRight className="w-3.5 h-3.5 opacity-0 -translate-x-1 group-hover/link:opacity-80 group-hover/link:translate-x-0 transition-all duration-200" />
                  </a>
                </li>
              ))}
            </ul>
          </div>

          {/* Platform */}
          <div>
            <h3 className={EYEBROW_CLASS}>02 / Platform</h3>
            <ul className="flex flex-col gap-3.5">
              {[
                { label: 'Dashboard', to: '/dashboard' },
                { label: 'Projects & Services', to: '/projects' },
                { label: 'Environments & Secrets', to: '/environments' },
                { label: 'Deployments', to: '/deployments' },
                { label: 'Deployment Reports', to: '/reports' },
              ].map((item) => (
                <li key={item.label}>
                  <Link to={item.to} className={FOOTER_LINK_CLASS}>
                    <span className="transition-transform duration-200 group-hover/link:translate-x-0.5">
                      {item.label}
                    </span>
                    <ArrowUpRight className="w-3.5 h-3.5 opacity-0 -translate-x-1 group-hover/link:opacity-80 group-hover/link:translate-x-0 transition-all duration-200" />
                  </Link>
                </li>
              ))}
            </ul>
          </div>

          {/* Workspace */}
          <div>
            <h3 className={EYEBROW_CLASS}>03 / Workspace</h3>
            <ul className="flex flex-col gap-3.5">
              {[
                { label: 'Create Account', to: '/register' },
                { label: 'Sign In', to: '/login' },
                { label: 'Account Settings', to: '/settings' },
                { label: 'Reset Password', to: '/password-reset' },
              ].map((item) => (
                <li key={item.label}>
                  <Link to={item.to} className={FOOTER_LINK_CLASS}>
                    <span className="transition-transform duration-200 group-hover/link:translate-x-0.5">
                      {item.label}
                    </span>
                    <ArrowUpRight className="w-3.5 h-3.5 opacity-0 -translate-x-1 group-hover/link:opacity-80 group-hover/link:translate-x-0 transition-all duration-200" />
                  </Link>
                </li>
              ))}
            </ul>
          </div>

          {/* Status, Contact & Connect Panel */}
          <div className="p-6 border border-white/20 bg-white/[0.06] rounded-[2px] flex flex-col justify-between gap-6">
            <div className="flex flex-col gap-4">
              <div className="inline-flex w-fit items-center gap-2 px-3 py-1.5 border border-[#37cd8f]/40 bg-[#37cd8f]/15 rounded-[2px] font-mono text-[12px] text-white">
                <span className="w-2 h-2 rounded-full bg-[#37cd8f] animate-pulse" />
                <span>All systems operational</span>
              </div>

              <div className="flex flex-col gap-2.5 text-[14.5px] text-white/90 pt-1">
                <a
                  href="mailto:hello@harborapp.tech"
                  className="inline-flex items-center gap-2.5 hover:text-white transition-colors"
                >
                  <Mail className="w-4 h-4 text-white/70 shrink-0" />
                  <span>hello@harborapp.tech</span>
                </a>
                <a
                  href="https://harborapp.tech"
                  target="_blank"
                  rel="noopener noreferrer"
                  className="inline-flex items-center gap-2.5 text-white/80 hover:text-white transition-colors"
                >
                  <Globe className="w-4 h-4 text-white/70 shrink-0" />
                  <span>harborapp.tech</span>
                </a>
              </div>
            </div>

            <div className="pt-4 border-t border-white/15 flex items-center justify-between gap-4">
              <span className="font-mono text-[11px] uppercase tracking-[0.14em] text-white/65">
                Follow Harbor
              </span>
              <div className="flex items-center gap-2.5">
                <a
                  href="https://github.com/shanelperera-exe/harbor"
                  target="_blank"
                  rel="noopener noreferrer"
                  aria-label="Harbor on GitHub"
                  className="w-9 h-9 border border-white/30 hover:border-white hover:bg-white hover:text-[#1d4ed8] rounded-[2px] flex items-center justify-center transition-all duration-200 hover:-translate-y-0.5"
                >
                  <FaGithub className="w-4 h-4" />
                </a>
                <a
                  href="https://www.linkedin.com"
                  target="_blank"
                  rel="noopener noreferrer"
                  aria-label="Harbor on LinkedIn"
                  className="w-9 h-9 border border-white/30 hover:border-white hover:bg-white hover:text-[#1d4ed8] rounded-[2px] flex items-center justify-center transition-all duration-200 hover:-translate-y-0.5"
                >
                  <FaLinkedin className="w-4 h-4" />
                </a>
              </div>
            </div>
          </div>
        </motion.div>

      </div>

      {/* ── FULL-BLEED OVERSIZED ANIMATED BRAND WORDMARK ──────────────────── */}
      <motion.a
        href="#"
        aria-label="Harbor home"
        initial={{ opacity: 0, y: 34 }}
        whileInView={{ opacity: 1, y: 0 }}
        viewport={{ once: true, amount: 0.15 }}
        transition={{ duration: 0.7, ease: [0.22, 1, 0.36, 1] }}
        className="group relative z-10 block w-full px-4 sm:px-8 lg:px-14 mt-4 mb-8 select-none"
      >
        <svg
          viewBox={wordmarkViewBox}
          preserveAspectRatio="xMidYMid meet"
          className="w-full h-auto block"
          role="img"
          aria-label="harbor"
        >
          <g ref={wordmarkGroupRef}>
            {/* Harbor Shield Mark */}
            <image
              href="/logos/harbor_dark.png"
              x="14"
              y="10"
              width="270"
              height="270"
              preserveAspectRatio="xMidYMid meet"
            />

            {/* Full-width Harbor Wordmark */}
            <text
              x="324"
              y="258"
              fill="#ffffff"
              fontFamily="'Roobert', sans-serif"
              fontSize="310"
              fontWeight="500"
              letterSpacing="-11"
            >
              harbor
            </text>
          </g>
        </svg>
      </motion.a>

      {/* ── COPYRIGHT ─────────────────────────────────────────────────────── */}
      <p className="relative z-10 text-center font-mono text-[13px] text-white/80 tracking-wide pt-2 px-5">
        © 2026 Harbor. All rights reserved.
      </p>
    </footer>
  );
}
