global using System;
global using TestExecutionPolicy = Doka.Graph.Testing.GraphTestExecutionPolicy;
global using System.Collections.Generic;
global using System.Collections.Concurrent;
global using System.Collections.ObjectModel;
global using System.Data;
global using System.Data.Common;
global using System.Diagnostics;
global using System.Globalization;
global using System.IO;
global using System.Linq;
global using System.Linq.Expressions;
global using System.Net;
global using System.Net.Sockets;
global using System.Reflection;
global using System.Runtime.Loader;
global using System.Security.Cryptography;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Threading;
global using System.Threading.Tasks;
global using Doka.Graph;

// WHY: Linked server sources use the policy's short type name after IDE reference cleanup.
global using Doka.Graph.Testing;
global using Doka.Graph.Testing.Compilation;
global using Doka.EntityFrameworkCore.Graph;

// WHY: The linked assembly-fixture attribute is outside its file-scoped namespace.
global using Doka.EntityFrameworkCore.Graph.MySql.Tests;
global using Doka.EntityFrameworkCore.MySql;
global using Microsoft.EntityFrameworkCore;
global using Microsoft.EntityFrameworkCore.Design;
global using Microsoft.EntityFrameworkCore.Diagnostics;
global using Microsoft.EntityFrameworkCore.Infrastructure;
global using Microsoft.EntityFrameworkCore.Metadata;
global using Microsoft.EntityFrameworkCore.Migrations;
global using Microsoft.EntityFrameworkCore.Migrations.Design;
global using Microsoft.EntityFrameworkCore.Scaffolding;
global using Microsoft.EntityFrameworkCore.Storage;
global using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.DependencyInjection.Extensions;
global using MySqlConnector;
global using DotNet.Testcontainers.Builders;
global using DotNet.Testcontainers.Containers;
global using Testcontainers.MariaDb;
global using Xunit;
