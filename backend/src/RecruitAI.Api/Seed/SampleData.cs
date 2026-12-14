using RecruitAI.Api.Data;
using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Seed;

/// <summary>
/// One read-only demo job with six SYNTHETIC resumes (fictional people) so visitors can
/// try the app without uploading anything. Embeddings and AI analyses are created on the
/// first "Rank" click and cached, so later visitors get instant results.
/// </summary>
public static class SampleData
{
    public static async Task EnsureAsync(IJobStore jobs, ICandidateStore candidates, CancellationToken ct)
    {
        if ((await jobs.GetSamplesAsync(ct)).Count > 0) return;

        var job = new Job
        {
            Title = ".NET Full Stack Developer (Angular)",
            IsSample = true,
            Description = """
                We are a product company building a SaaS CRM used by 500+ businesses.
                Role: .NET Full Stack Developer, 2-5 years of experience, Mumbai (hybrid).

                Responsibilities:
                - Design and build REST APIs with C# and ASP.NET Core (.NET 8)
                - Build responsive Angular (v14+) features with TypeScript and RxJS
                - Work with microservices, an API gateway and background jobs
                - Design schemas and optimize queries in SQL Server and MongoDB
                - Integrate third-party APIs and deploy to AWS or Azure
                - Own features from requirement to production support in an Agile team

                Must have: C#, ASP.NET Core Web API, Angular, SQL Server, REST, Git.
                Nice to have: MongoDB, microservices, gRPC, AWS, Docker, unit testing (xUnit/NUnit), CI/CD.
                """
        };
        await jobs.InsertAsync(job, ct);

        foreach (var (name, text) in Resumes)
        {
            await candidates.InsertAsync(new Candidate
            {
                JobId = job.Id,
                Name = name,
                FileName = name.Replace(' ', '_') + "_Resume.pdf",
                ResumeText = text
            }, ct);
        }
    }

    private static readonly (string Name, string Text)[] Resumes =
    [
        ("Ananya Kulkarni", """
            Ananya Kulkarni | Full Stack .NET Developer | Pune | 4 years
            Experience: Senior Software Engineer, FinServe Tech (2022-present)
            - Built ASP.NET Core 8 Web APIs for a loan-management platform used by 40 banks
            - Angular 16 front end with RxJS, NgRx state management and reusable component library
            - Split a monolith into 6 microservices behind YARP API gateway; Hangfire for scheduled jobs
            - SQL Server: tuned stored procedures and indexes, cut report time from 40s to 3s
            - Docker, Azure DevOps CI/CD pipelines, xUnit tests with 80% coverage
            Software Engineer, CodeNest (2021-2022): ASP.NET MVC, jQuery, SQL Server
            Skills: C#, .NET 8, ASP.NET Core, EF Core, Angular, TypeScript, SQL Server, MongoDB (basic), Azure, Docker, Git
            Education: B.E. Computer Engineering, Pune University
            """),
        ("Rahul Verma", """
            Rahul Verma | MERN Stack Developer | Bengaluru | 3 years
            Experience: Software Developer, ShopKart (2022-present)
            - Built e-commerce features with React 18, Redux Toolkit and Node.js/Express REST APIs
            - MongoDB data modelling, aggregation pipelines, Redis caching
            - Deployed on AWS (EC2, S3, Lambda) with GitHub Actions
            Intern, WebWorks (2021): HTML, CSS, JavaScript
            Skills: JavaScript, TypeScript, React, Node.js, Express, MongoDB, Redis, AWS, Jest
            Education: B.Tech Information Technology
            """),
        ("Sneha Iyer", """
            Sneha Iyer | Java Backend Developer | Chennai | 5 years
            Experience: Senior Java Developer, PayLink (2020-present)
            - Spring Boot microservices for payments; Kafka event streaming; Spring Cloud Gateway
            - PostgreSQL and Oracle performance tuning
            - Kubernetes deployments on AWS EKS, JUnit and Mockito testing
            Skills: Java 17, Spring Boot, Microservices, Kafka, PostgreSQL, Oracle, Docker, Kubernetes, AWS, Angular (basic, 1 project)
            Education: M.C.A.
            """),
        ("Arjun Patil", """
            Arjun Patil | Junior .NET Developer | Mumbai | 1 year
            Experience: Associate Software Engineer, InfoBridge Solutions (2025-present)
            - Developing ASP.NET Core Web API endpoints for an HR portal
            - Angular 15 forms and tables for leave management module
            - Writing SQL Server queries and stored procedures
            Projects: Online Library System (ASP.NET Core MVC, SQL Server), Weather app (Angular)
            Skills: C#, ASP.NET Core, Angular, TypeScript, SQL Server, Git, Postman
            Education: PG-DAC, C-DAC; B.Sc. Computer Science
            """),
        ("Farhan Shaikh", """
            Farhan Shaikh | .NET Solution Architect | Hyderabad | 11 years
            Experience: Lead Architect, CloudScale Systems (2018-present)
            - Designed event-driven microservices on Azure (AKS, Service Bus, Cosmos DB) for 2M users
            - Led a team of 14 developers; defined coding standards and architecture reviews
            - .NET 8, gRPC, Dapr, Azure API Management, Terraform
            Senior Developer, BizSoft (2013-2018): ASP.NET MVC, WCF, AngularJS, SQL Server
            Skills: C#, .NET, Azure, Microservices, gRPC, Kubernetes, SQL Server, Cosmos DB, AngularJS, Leadership
            Education: B.E. Electronics
            """),
        ("Meera Joshi", """
            Meera Joshi | QA Automation Engineer | Mumbai | 4 years
            Experience: QA Engineer, TestRight (2021-present)
            - Selenium WebDriver and C# NUnit automation framework for a CRM web app
            - API testing with Postman and RestSharp; SQL Server data validation
            - Azure DevOps pipelines for nightly regression
            Skills: C#, Selenium, NUnit, SpecFlow, Postman, SQL Server, Azure DevOps, Agile
            Education: B.E. Information Technology
            """)
    ];
}
