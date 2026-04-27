Smart Apartment Data
Technical Assessment

Congratulations, you’ve made it to the next phase of our screening process. We know your time is
valuable, so our objective is to advance this process forward as quickly and efficiently as possible. The
goal is to assess your ability to read documentation and figure technology on your own. You have
approximately three (3) hours to complete this assessment, so please plan your time carefully.
Background
In this assignment you are asked to build a simple solution using C# .NET Core, version 7. Your solution
will issue a GET request to Google Geocode API and using an AWS Lambda Function and store its
results in AWS DynamoDB database as cache for 30-days, such that subsequent requests are not
routed through Google API but rather fetched from this cache.
You will need to setup a free-tier account to
1. Google Cloud, specifically activate the geocoding service.
2. AWS, specifically lambda and DynamoDB

Functional Requirements:
1. Your lambda function will utilize a GET function with US address parameters and will output the

google full response, not just the geocode. For example, https://my-lambda-function-on-
aws/Geocode?address=70 Vanderbilt Ave, New York, NY 10017, United States

2. Your lambda function will check whether the response is cache and if so, fetch it from the
dynamo db catch for up to 30 days. After 30 days you must send the request to google
regardless of cache.

3. Elegant enterprise-ready design (e.g. best practices, clean code, etc.).
Presentation
• The goal is to highlight enterprise‐grade design decisions as much as functionality.
• Use any recorder you prefer (Zoom, Loom, etc.). Share your editor/terminal/console while you
explain and run the solution.
• Keep it focused: 5–10 minutes, narrated in English.
Guidelines:
• Evidence of production‐readiness: dependency injection, error handling, logging/observability
(e.g., CloudWatch logs), and basic test coverage if included.

• How configuration/secrets are handled (e.g., app settings, environment variables, AWS
Parameter Store/Secrets Manager). Do not hard‐code secrets.
• The 30‐day caching behavior using DynamoDB (first call goes to Google; subsequent calls return
the cached response until the TTL expires).
• How the Lambda endpoint is invoked (e.g., test with a sample U.S. address) and the full Google
Geocoding API response returned by your function.
• Your code structure and architecture (projects, layers, and key classes).
• Your video must clearly show:
Record a screen‐share video (5–10 minutes total) that walks through your solution and demonstrates it
running end‐to‐end.
Your solution will be evaluated on how well it’s designed and implemented as an enterprise solution.
Please make sure you send us the final version, clean and ready for a final “master” branch commit.
Upload both your video presentation (mp4) and to Google drive (or something like it) and email us a
public link where we can download the content. Please email to hr@smartapartmentdata.com

What Success looks like
We are not interested in “making it work”, but rather HOW you do it. A successful implementation is
one that is well-organized, can easily be extended and implemented by other developers when adding
new. It must also be Clean so it’s simple to understand and one that uses today’s best practices.