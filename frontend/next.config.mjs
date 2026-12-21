/** @type {import('next').NextConfig} */
const nextConfig = {
  reactStrictMode: true,
  poweredByHeader: false,
  output: "standalone", // small production image (see frontend/Dockerfile)
  // Development helper: set DEV_API_PROXY=http://localhost:3001 to forward /proxy-api/* to the API (same-origin calls, no CORS).
  // Leave it unset in production.
  async rewrites() {
    const target = process.env.DEV_API_PROXY;
    return target ? [{ source: "/proxy-api/:path*", destination: `${target}/api/:path*` }] : [];
  },
  async headers() {
    return [
      {
        source: "/:path*",
        headers: [
          { key: "X-Frame-Options", value: "DENY" },
          { key: "X-Content-Type-Options", value: "nosniff" },
          { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
          { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
          { key: "Strict-Transport-Security", value: "max-age=31536000; includeSubDomains" },
        ],
      },
    ];
  },
};
export default nextConfig;
