import Link from "@docusaurus/Link";
import Layout from "@theme/Layout";
import useDocusaurusContext from "@docusaurus/useDocusaurusContext";

const features = [
  {
    title: "Restartable jobs",
    description:
      "Persist job metadata and checkpoints so interrupted workloads can resume from saved progress.",
    link: "/docs/concepts/restartability",
    label: "Learn about restartability",
  },
  {
    title: "Chunk-oriented processing",
    description:
      "Build bounded-memory pipelines from readers, processors, and writers, with retry and skip policies.",
    link: "/docs/concepts/chunk-processing",
    label: "Explore chunk processing",
  },
  {
    title: "Built for .NET applications",
    description:
      "Integrate relational providers, OpenTelemetry, Aspire, and file-format adapters into your host.",
    link: "/docs/reference/packages",
    label: "Browse the package reference",
  },
];

function FeatureCard({ title, description, link, label }) {
  return (
    <article className="col col--4">
      <div className="bilrostFeatureCard">
        <h2>{title}</h2>
        <p>{description}</p>
        <Link to={link}>{label} &rarr;</Link>
      </div>
    </article>
  );
}

export default function Home() {
  const { siteConfig } = useDocusaurusContext();

  return (
    <Layout
      title="Home"
      description="Documentation for Bilrost, restartable batch processing for .NET."
    >
      <header className="hero hero--primary bilrostHero">
        <div className="container">
          <p className="bilrostEyebrow">BATCH PROCESSING FOR .NET</p>
          <h1 className="hero__title">{siteConfig.title}</h1>
          <p className="hero__subtitle">{siteConfig.tagline}</p>
          <div className="bilrostHeroActions">
            <Link className="button button--secondary button--lg" to="/docs">
              Explore the documentation
            </Link>
            <Link className="button button--outline button--primary button--lg" to="/docs/getting-started/installation">
              Get started
            </Link>
          </div>
        </div>
      </header>
      <main className="container margin-vert--xl">
        <div className="row">
          {features.map((feature) => (
            <FeatureCard key={feature.title} {...feature} />
          ))}
        </div>
      </main>
    </Layout>
  );
}
